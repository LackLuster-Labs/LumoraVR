// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// a change is kept the moment its made, otherwise a bad rebind of the key that gets you here could never be
// undone - xlinka
public sealed partial class SettingsScreen
{
    private const string KindBindSearch = "bindsearch";
    private const string KindBindSection = "bindsection";
    private const string KindBindRow = "bindrow";
    // which sections are open on each page
    private const string OpenSectionsKey = "Dash.BindSections";

    private readonly List<BindSheet> _sheets = new();
    private int _bindsRead;
    private bool _askAdds;
    private AskButton _askPressed;
    private InputBinding? _askHeld;
    private int _askStep;

    // the button a pointer is on while a row asks. the press itself never reaches it, see InputBindingMap.CaptureClick
    internal AskButton OverAskButton { get; set; }

    private BindSheet? SheetAt(string path) => _sheets.Find(sheet => sheet.Path == path);

    // whatever the page already has goes above the keybinds
    private void AddSheet(BindPage page, string path, LocaleText resetMessage)
    {
        if (BindingMap is not { } map)
            return;
        var sheet = new BindSheet(page, path);
        _sheets.Add(sheet);
        Header(path, "Binds", "Settings.Controls.Section.Keybinds".AsLocale("Keybinds"));
        sheet.Above.AddRange(_entries.ItemsAt(path));
        sheet.Above.Add(new ListingCustom(path + ".search", KindBindSearch) { Tag = sheet });
        sheet.Below.Add(new ListingAction(path + ".reset", "Settings.Controls.ResetPage".AsLocale("Every bind on this page back to stock"))
        {
            ButtonLabel = "Settings.Controls.ResetPage.Button".AsLocale("Reset page"),
            Invoke = () => AskResetPage(sheet, resetMessage),
            Destructive = true,
        });
        foreach (var set in map.Sets)
        {
            var section = new BindSection(sheet, set, KindBindSection);
            foreach (var action in set.Actions)
                section.Rows.Add(new BindRow(sheet, action, KindBindRow));
            sheet.Sections.Add(section);
        }
        ReadOpenSections(sheet);
    }

    // read again when a bind changed here or anywhere else: another screen, an account's own binds, settings brought in
    // from a file, a pad with other letters on it
    private void ReadSheet(BindSheet sheet, bool fresh = false)
    {
        if (BindingMap is not { } map)
            return;
        int now = StateOfBinds(map);
        if (now == _bindsRead && !fresh)
            return;
        _bindsRead = now;
        foreach (var section in sheet.Sections)
        {
            foreach (var row in section.Rows)
                row.Read(map);
        }
        Compose(sheet);
    }

    private static int StateOfBinds(InputBindingMap map)
    {
        var state = new HashCode();
        var sets = map.Sets;
        for (int s = 0; s < sets.Count; s++)
        {
            var actions = sets[s].Actions;
            for (int a = 0; a < actions.Count; a++)
            {
                var bindings = actions[a].Bindings;
                for (int b = 0; b < bindings.Count; b++)
                    state.Add(RuntimeHelpers.GetHashCode(bindings[b]));
                state.Add(bindings.Count);
            }
        }
        var input = Engine.Current?.InputInterface;
        state.Add(LocaleManager.CurrentLocale);
        state.Add(PadIn);
        state.Add(InputHints.Family);
        state.Add(input?.ActiveVRDriver?.LeftInteractionProfile);
        state.Add(input?.ActiveVRDriver?.RightInteractionProfile);
        return state.ToHashCode();
    }

    private void Compose(BindSheet sheet)
    {
        if (BindingMap is not { } map)
            return;
        bool searching = sheet.Search.Length > 0;
        bool any = false, drawerLeft = false;
        _entries.Clear(sheet.Path);
        foreach (var item in sheet.Above)
            _entries.Add(sheet.Path, item);
        foreach (var section in sheet.Sections)
        {
            section.Shown = section.Changed = 0;
            foreach (var row in section.Rows)
            {
                if (!BindList.Lists(map, sheet.Page, row.Action) || (searching && !row.Matches(sheet.Search)))
                    continue;
                if (section.Shown++ == 0)
                    _entries.Add(sheet.Path, section.Item);
                if (row.Changed)
                    section.Changed++;
                if (!section.Open && !searching)
                    continue;
                _entries.Add(sheet.Path, row.Item);
                drawerLeft |= ReferenceEquals(sheet.Drawer, row);
            }
            any |= section.Shown > 0;
        }
        if (!drawerLeft)
            sheet.Drawer = null;
        if (!any && searching)
        {
            _entries.Add(sheet.Path, new ListingLabel(sheet.Path + ".nothing", "Binds.Nothing".AsLocale("Nothing found"),
                () => "Binds.Nothing.Hint".AsLocale("No bind on this page is called that or uses that key. Try the other devices' pages").Resolve())
            {
                Kind = KindProse,
            });
        }
        foreach (var item in sheet.Below)
            _entries.Add(sheet.Path, item);
        RefreshBinds();
    }

    // the rows can be taller or fewer now, the list stays where it was scrolled to
    private void RefreshBinds()
    {
        _entryView?.HoldPlace();
        _entryView?.Refresh();
        MarkDirty();
    }

    internal void ToggleSection(BindSection section)
    {
        // sections cant fold during a search
        if (section.Sheet.Search.Length > 0)
            return;
        CancelPendingRebind();
        section.Open = !section.Open;
        SaveOpenSections();
        Compose(section.Sheet);
    }

    internal void FoldAll(BindSheet sheet, bool open)
    {
        CancelPendingRebind();
        foreach (var section in sheet.Sections)
            section.Open = open;
        SaveOpenSections();
        Compose(sheet);
    }

    internal void FindBinds(BindSheet sheet, string search)
    {
        search = search.Trim();
        if (sheet.Search == search)
            return;
        CancelPendingRebind();
        sheet.Search = search;
        Compose(sheet);
    }

    private static string KeyOf(BindPage page) => page switch
    {
        BindPage.Keys => "keys",
        BindPage.Pad => "pad",
        _ => "vr",
    };

    // only the first group is open until a fold gets saved
    private static void ReadOpenSections(BindSheet sheet)
    {
        foreach (string page in (Settings.ReadValue(OpenSectionsKey, string.Empty) ?? string.Empty).Split(';'))
        {
            int colon = page.IndexOf(':');
            if (colon < 0 || page[..colon] != KeyOf(sheet.Page))
                continue;
            var open = page[(colon + 1)..].Split(',');
            foreach (var section in sheet.Sections)
                section.Open = Array.IndexOf(open, section.Set.Name) >= 0;
            return;
        }
        if (sheet.Sections.Count > 0)
            sheet.Sections[0].Open = true;
    }

    private void SaveOpenSections()
    {
        var pages = new List<string>();
        foreach (var sheet in _sheets)
        {
            var open = new List<string>();
            foreach (var section in sheet.Sections)
            {
                if (section.Open)
                    open.Add(section.Set.Name);
            }
            pages.Add(KeyOf(sheet.Page) + ":" + string.Join(',', open));
        }
        Settings.WriteValue(OpenSectionsKey, string.Join(';', pages));
    }

    internal void ToggleDrawer(BindRow row)
    {
        CancelPendingRebind();
        row.Sheet.Drawer = ReferenceEquals(row.Sheet.Drawer, row) ? null : row;
        RefreshBinds();
    }

    internal void ClearBind(BindRow row) => Alter(row, map => map.ClearBindings(row.Action, row.Sheet.Devices));

    internal void ResetBind(BindRow row) => Alter(row, map => map.ResetToDefaults(row.Action, row.Sheet.Devices));

    internal void InvertBind(BindRow row) => Alter(row, map => map.InvertBindings(row.Action, row.Sheet.Devices));

    internal void RemoveBind(BindRow row, BindChip chip) => Alter(row, map =>
    {
        foreach (var binding in chip.Bindings)
            map.RemoveBinding(row.Action, binding);
    });

    private void Alter(BindRow row, Action<InputBindingMap> change)
    {
        CancelPendingRebind();
        if (BindingMap is not { } map)
            return;
        change(map);
        KeepBinds(row.Sheet);
    }

    private void KeepBinds(BindSheet? sheet)
    {
        PersistBindings();
        if (sheet != null)
            ReadSheet(sheet, fresh: true);
        _entryView?.RefreshValues();
    }

    private static void PersistBindings() => Engine.Current?.InputInterface?.SaveBindingOverrides();

    private void AskResetPage(BindSheet sheet, LocaleText message)
        => ModalHost.Confirm(Slot, "Settings.Controls.ResetPage.Title".AsLocale("Reset this page?"), message,
            "Settings.Controls.ResetPage.Button".AsLocale("Reset page"), () =>
            {
                if (IsDestroyed || BindingMap is not { } map)
                    return;
                CancelPendingRebind();
                map.ResetAllToDefaults(sheet.Devices);
                KeepBinds(sheet);
            });

    // a controller that isn't here has its buttons picked off a list instead
    internal void AskForBind(BindRow row, bool add)
    {
        CancelPendingRebind();
        if (BindingMap is not { } map)
            return;
        _askAdds = add;
        if (row.Sheet.Page != BindPage.Keys && !map.IsDeviceAvailable(row.Sheet.Devices[0]))
        {
            PickBind(row);
            return;
        }
        OverAskButton = _askPressed = AskButton.None;
        map.CaptureClick = TookAskClick;
        map.BeginCapture(row.Action, add, row.Sheet.Devices);
        RefreshBinds();
    }

    internal void StopAsking() => CancelPendingRebind();

    // a click on the rows own ask buttons isnt the answer
    private bool TookAskClick()
    {
        _askPressed = OverAskButton;
        return _askPressed != AskButton.None;
    }

    private void CancelPendingRebind()
    {
        var map = BindingMap;
        map?.Vehicles.CancelLearn();
        if (map == null || map.CaptureStatus != InputBindingMap.CaptureState.Listening)
            return;
        EndCapture(map);
    }

    private void EndCapture(InputBindingMap map)
    {
        map.ClearCapture();
        map.CaptureClick = null;
        OverAskButton = _askPressed = AskButton.None;
        RefreshBinds();
    }

    // polls the map's listener, doesn't drive it. capture runs inside the input pass where the raw devices are, this
    // only notices when it's done
    private void PumpRebindCapture()
    {
        if (!OnControls || BindingMap is not { } map)
            return;
        switch (map.CaptureStatus)
        {
            case InputBindingMap.CaptureState.Listening when _askPressed == AskButton.Pick && AskingRow(map) is { } asking:
                EndCapture(map);
                PickBind(asking);
                break;
            case InputBindingMap.CaptureState.Listening when _askPressed != AskButton.None:
                EndCapture(map);
                break;
            case InputBindingMap.CaptureState.Listening:
                if (!ReferenceEquals(_askHeld, map.CaptureHeld) || _askStep != map.CaptureStep)
                    RefreshBinds();
                _askHeld = map.CaptureHeld;
                _askStep = map.CaptureStep;
                break;
            case InputBindingMap.CaptureState.Captured:
                EndCapture(map);
                KeepBinds(SheetAt(_activeCategory));
                break;
            case InputBindingMap.CaptureState.Cancelled:
                EndCapture(map);
                break;
        }
    }

    private BindRow? AskingRow(InputBindingMap map)
    {
        if (map.CaptureStatus != InputBindingMap.CaptureState.Listening || SheetAt(_activeCategory) is not { } sheet)
            return null;
        foreach (var section in sheet.Sections)
        {
            foreach (var row in section.Rows)
            {
                if (ReferenceEquals(row.Action, map.CaptureTarget))
                    return row;
            }
        }
        return null;
    }

    internal BindAsk AskOf(BindRow row)
    {
        if (BindingMap is not { } map || map.CaptureStatus != InputBindingMap.CaptureState.Listening
            || !ReferenceEquals(map.CaptureTarget, row.Action) || row.Sheet.Path != _activeCategory)
            return default;
        var page = row.Sheet.Page;
        string name = row.Action.Label;
        int steps = page == BindPage.Keys ? InputBindingMap.StepsFor(row.Action, ControlRef.Key(Key.A))
            : row.Action.AsksEachWay ? row.Action.Kind == InputActionKind.Analog2D ? 4 : 2 : 1;
        string way = steps > 1 ? BindWords.WayOf(map, row.Action, map.CaptureStep).Resolve() : string.Empty;
        var title = (page, steps > 1) switch
        {
            (BindPage.Keys, false) => "Binds.Ask.Key".AsLocale("Press a key for {0}", name),
            (BindPage.Keys, true) => "Binds.Ask.KeyWay".AsLocale("Press the key for {0}, {1}", name, way),
            (BindPage.Pad, false) => "Binds.Ask.Pad".AsLocale("Press something on the gamepad for {0}", name),
            (BindPage.Pad, true) => "Binds.Ask.PadWay".AsLocale("Press the gamepad button for {0}, {1}", name, way),
            (_, false) => "Binds.Ask.VR".AsLocale("Press something on a controller for {0}", name),
            _ => "Binds.Ask.VRWay".AsLocale("Press the controller button for {0}, {1}", name, way),
        };
        var hint = map.CaptureHeld is { } held ? "Binds.Ask.LetGo".AsLocale("Let go to keep {0}", BindWords.Of(map, held))
            : map.CaptureStep > 0 ? "Binds.Ask.Step".AsLocale("{0} of {1}. Esc cancels", map.CaptureStep + 1, steps)
            : page == BindPage.Keys ? "Binds.Ask.Key.Hint".AsLocale("Mouse buttons and the wheel count too. Esc cancels")
            : "Binds.Ask.Pad.Hint".AsLocale("Sticks and triggers count too. Wait a few seconds and it stays as it was");
        return new BindAsk(true, title.Resolve(), hint.Resolve(), page != BindPage.Keys);
    }

    internal void PickBind(BindRow row)
    {
        bool add = _askAdds;
        _askAdds = false;
        CancelPendingRebind();
        OpenPicker(row, add, null);
    }

    private void OpenPicker(BindRow row, bool add, List<InputBinding>? soFar)
    {
        var action = row.Action;
        var host = ModalHost.For(Slot);
        if (BindingMap is not { } map || host == null)
            return;
        var device = row.Sheet.Devices[0];
        var controls = new List<ControlRef>();
        var sides = device == InputDeviceKind.VRController ? new[] { Chirality.Left, Chirality.Right } : new[] { Chirality.None };
        foreach (var side in sides)
        {
            foreach (string id in InputControlCatalog.ControlsFor(device))
                controls.Add(new ControlRef(device, id, side));
        }

        var request = new ModalRequest
        {
            Title = action.AsksEachWay ? "Settings.Vehicles.PickWay".AsLocale("Choose the one for {0}, {1}", action.Label, BindWords.WayOf(map, action, soFar?.Count ?? 0).Resolve())
                : "Settings.Controls.PickBinding".AsLocale("Bind {0}", action.Label),
            Message = "Settings.Controls.PickBindingHint".AsLocale("Choose a controller input. The controller does not need to be connected."),
            SearchChoices = true,
            CloseOnChoice = true,
            Invoker = Slot,
            ChoiceChanged = index =>
            {
                if (index < 0 || index >= controls.Count || IsDestroyed)
                    return;
                if (soFar != null || InputBindingMap.StepsFor(action, controls[index]) > 1)
                    PickWay(row, add, controls[index], soFar ?? new List<InputBinding>());
                else if (map.BindControllerControl(action, controls[index], add))
                    PumpRebindCapture();
            },
        };
        for (int i = 0; i < controls.Count; i++)
        {
            request.AddChoice(BindWords.Listed(map, controls[i]));
            foreach (var binding in action.Bindings)
            {
                if (binding.Control == controls[i] && request.SelectedChoice < 0)
                    request.SelectedChoice = i;
            }
        }
        request.AddOption("Modal.Cancel".AsLocale("Cancel"));
        if (map.IsDeviceAvailable(device))
        {
            request.AddOption("Settings.Controls.Listen".AsLocale("Listen for input"));
            request.Completed = result =>
            {
                if (result.Index == 1 && !IsDestroyed)
                    AskForBind(row, add);
            };
        }
        host.Open(request);
    }

    // asks for one direction after the other, a whole stick covers them all at once
    private void PickWay(BindRow row, bool add, ControlRef picked, List<InputBinding> soFar)
    {
        if (BindingMap is not { } map)
            return;
        var action = row.Action;
        if (InputControlCatalog.IsVectorControl(picked))
        {
            if (map.BindControllerControl(action, picked, add))
                PumpRebindCapture();
            return;
        }
        bool both = action is Analog2DAction;
        int step = soFar.Count;
        soFar.Add(new InputBinding(picked, target: both ? step < 2 ? BindingAxis.Y : BindingAxis.X : BindingAxis.Auto,
            scale: step is 1 or 2 ? -1f : 1f));
        if (soFar.Count < (both ? 4 : 2))
        {
            OpenPicker(row, add, soFar);
            return;
        }
        if (add)
        {
            foreach (var binding in action.Bindings)
            {
                if (binding.Control.Device == picked.Device)
                    soFar.Add(binding);
            }
        }
        map.ReplaceBindings(action, soFar, picked.Device);
        KeepBinds(row.Sheet);
    }
}
