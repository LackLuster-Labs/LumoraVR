// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// the inventory opened in the pane, a thing to send in a chat or a photo for a report
public sealed partial class PeopleScreen
{
    private PickPurpose _pick;
    private PersonTab _pickReturnTab = PersonTab.Profile;
    private InventoryPicker? _picker;

    private InventoryPicker Picker => _picker ??= new InventoryPicker(() => _inventory, () => World,
        () => _pane == PaneView.Pick, () =>
        {
            _paneDirty = true;
            _headerDirty = true;
        });

    // flush the focused field into its draft first, pressing a button is also a focus loss
    private void FlushTyping()
    {
        var typing = TextInput.Focused;
        if (typing != null && !typing.IsDestroyed && typing.Slot != null && _personPane != null
            && typing.Slot.IsDescendantOf(_personPane))
            typing.Unfocus();
    }

    // THE PICKER

    private void OpenPicker(PickPurpose purpose)
    {
        if (_pane != (purpose == PickPurpose.Report ? PaneView.Report : PaneView.Person))
            return;
        FlushTyping();
        _pick = purpose;
        _pickReturnTab = _tab;
        LeaveChat();
        _pane = PaneView.Pick;
        _paneError = null;
        _paneNotice = null;
        _headerDirty = true;
        _body?.ResetToTop();
        Picker.Open(items: purpose == PickPurpose.Item);
    }

    private void ClosePicker()
    {
        if (_pane != PaneView.Pick)
            return;
        if (_pick == PickPurpose.Report)
        {
            _pane = PaneView.Report;
            _headerDirty = true;
            _paneDirty = true;
            _body?.ResetToTop();
            return;
        }
        _pane = PaneView.Person;
        var back = _pickReturnTab;
        _tab = back == PersonTab.Chat ? PersonTab.Profile : back;
        SetTab(back, force: true);
        _headerDirty = true;
        _paneDirty = true;
    }

    private string PickPath() => Picker.Path(PeopleLocale.Inventory.Resolve());

    private void BuildPickItems()
    {
        _bodyItems.AddRoot(new PeopleNoteItem("pick.hint", _pick == PickPurpose.Item ? PeopleLocale.PickItemHint : PeopleLocale.PickPictureHint));
        if (Picker.Load == InventoryPicker.LoadState.Loading)
        {
            _bodyItems.AddRoot(new PeopleNoteItem("pick.loading", PeopleLocale.Loading));
            return;
        }
        if (!string.IsNullOrEmpty(Picker.Problem))
            _bodyItems.AddRoot(new PeopleNoteItem("pick.problem", Picker.Problem!) { Tint = DashTheme.Warning, Wrap = true, Height = 40f });

        var tiles = Picker.Tiles(out int choosable);
        if (choosable == 0 && Picker.Load == InventoryPicker.LoadState.Loaded)
            _bodyItems.AddRoot(new PeopleNoteItem("pick.empty", PeopleLocale.PickEmpty));
        Picker.AddRows(_bodyItems, tiles, BodyWidth());
    }

    private void PickTile(PeopleTile tile)
    {
        if (!tile.Enabled)
        {
            if (_pick == PickPurpose.Item)
            {
                _paneError = PeopleLocale.NotUploaded.Resolve();
                _paneDirty = true;
            }
            return;
        }
        if (Picker.Step(tile))
        {
            _body?.ResetToTop();
            _headerDirty = true;
            return;
        }
        switch (_pick)
        {
            case PickPurpose.Item:
                var entry = tile.Entry;
                ClosePicker();
                SendItem(entry);
                break;
            case PickPurpose.Report:
                Picker.PictureOf(tile, hash =>
                {
                    if (_pane != PaneView.Pick || _pick != PickPurpose.Report)
                        return;
                    ClosePicker();
                    UseReportPhoto(hash);
                });
                break;
        }
    }
}
