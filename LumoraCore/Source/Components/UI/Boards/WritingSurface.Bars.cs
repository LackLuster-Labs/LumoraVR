// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

public abstract partial class WritingSurface
{
    protected const float BarHeight = 38f;
    protected const float BarRoom = BoardParts.Pad + BarHeight + 10f;

    private const float OptionsWidth = 330f;
    private const float ToastTime = 8f;

    private Text? _name;
    private Text? _access;
    private BoardChip? _options;
    private Slot? _sheet;
    private Slot? _sheetContent;
    private bool _optionsOpen;
    private Slot? _toast;
    private BoardStep? _toastStep;
    private float _toastLeft;

    private protected void BuildBar(Slot content, float2 size, params (LocaleText Words, string Icon, Action Press)[] more)
    {
        float right = size.x - BoardParts.Pad;
        // the pictures get dropped first, the board name only gets cut after that
        float all = size.x - BoardParts.Pad * 2f - Parts.Width(ShownName, DashTheme.FontTitle, strong: true) - 24f - BarWidth(BoardLocale.Options, true);
        foreach (var (words, _, _) in more)
            all -= BarWidth(words, true) + BoardParts.Gap;
        bool icons = all >= 0f;
        float options = BarWidth(BoardLocale.Options, icons);
        right -= options;
        _options = Parts.Chip(content, BoardLocale.Options, () => { _optionsOpen = !_optionsOpen; _sheetStale = true; }, right, BoardParts.Pad, options, BarHeight);
        if (icons)
            _options.With("settings");
        foreach (var (words, icon, press) in more)
        {
            float wide = BarWidth(words, icons);
            right -= wide + BoardParts.Gap;
            var chip = Parts.Chip(content, words, press, right, BoardParts.Pad, wide, BarHeight);
            if (icons)
                chip.With(icon);
            _barChips.Add(chip);
        }
        float room = right - BoardParts.Pad - 12f;
        float name = MathF.Min(room, MathF.Max(120f, room * 0.45f));
        _name = Parts.Label(content, "BoardName", DashTheme.FontTitle, DashTheme.Text, BoardParts.Pad + 2f, BoardParts.Pad, name, BarHeight, strong: true);
        _access = Parts.Label(content, "Access", BoardParts.FontSmall, DashTheme.Warning, BoardParts.Pad + name + 12f, BoardParts.Pad,
            MathF.Max(0f, room - name - 12f), BarHeight, TextHorizontalAlignment.Right);
        _sheetStale = true;
    }

    private float BarWidth(LocaleText words, bool icon) => MathF.Max(92f, BoardChip.Wide(Parts, words.Resolve(), icon));

    private readonly System.Collections.Generic.List<BoardChip> _barChips = new();
    private bool _sheetStale;

    private protected void RefreshBar()
    {
        if (_name == null || _name.IsDestroyed)
            return;
        Show(_name, ShownName);
        Show(_access!, WhyNot.Resolve());
        foreach (var chip in _barChips)
            chip.Paint(on: false, can: MayWrite);
        _options!.Paint(on: _optionsOpen, can: true);
        if (_optionsOpen)
            _sheetStale = true;
    }

    internal static void Show(Text text, string words)
    {
        if (!text.IsDestroyed && text.Content.Value != words)
            text.Content.Value = words;
    }

    private protected void TickBars()
    {
        if (_sheetStale && _content is { IsDestroyed: false } content)
        {
            _sheetStale = false;
            LayOptions(content);
        }
        if (_toast is { IsDestroyed: false, ActiveSelf.Value: true })
        {
            _toastLeft -= World!.Time.Delta;
            if (_toastLeft <= 0f)
                _toast.ActiveSelf.Value = false;
        }
    }

    private protected void DropBars()
    {
        _barChips.Clear();
        _name = _access = null;
        _options = null;
        _sheet = _sheetContent = _toast = null;
    }

    // solid or the words under it read through. there are only three bands over a canvas, a sheet takes one and what stands
    // on it takes the next
    private protected Slot Over(Slot content, string name, float x, float top, float width, float height, int level)
    {
        var slot = BoardParts.Box(content, name, x, top, width, height);
        slot.AttachComponent<DrawBatchRoot>().OverlayLevel = level;
        SettingsUI.Panel(slot, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusCard);
        // takes the presses that miss the controls, otherwise they land on the board underneath
        slot.AttachComponent<PointerElement>();
        return slot;
    }

    private protected static Slot On(Slot sheet, int level)
    {
        var slot = SettingsUI.Fill(sheet, "On");
        slot.AttachComponent<DrawBatchRoot>().OverlayLevel = level;
        return slot;
    }

    private string _optionsBuilt = string.Empty;

    private void LayOptions(Slot content)
    {
        if (!_optionsOpen)
        {
            _optionsBuilt = string.Empty;
            if (_sheet is { IsDestroyed: false })
                _sheet.Destroy();
            _sheet = null;
            return;
        }
        bool manage = MayManage, write = MayWrite;
        string built = $"{manage}{write}{(int)Access.Value}{OwnerName.Value}{Caption.Value}{_built}{_language}{Parts.Generation}";
        if (built == _optionsBuilt && _sheet is { IsDestroyed: false })
            return;
        // the name field in here has focus, a rebuild would kill it so the sheet waits
        if (_sheet is { IsDestroyed: false } && TextInput.Focused is { IsDestroyed: false } field && field.Slot.IsDescendantOf(_sheet))
        {
            _sheetStale = true;
            return;
        }
        _optionsBuilt = built;
        if (_sheet is { IsDestroyed: false })
            _sheet.Destroy();

        float width = MathF.Min(OptionsWidth, _built.x - BoardParts.Pad * 2f);
        const float pad = 14f, row = BoardParts.Control;
        float noteHeight = manage ? 0f : 40f;
        float height = pad + 22f + row + 14f + 22f + (row + 6f) * 3f + noteHeight + pad - 6f;
        _sheet = Over(content, "Options", _built.x - BoardParts.Pad - width, BoardParts.Pad + BarHeight + 6f, width, height, 1);
        _sheetContent = On(_sheet, 2);
        float y = pad, inner = width - pad * 2f;
        Parts.Label(_sheetContent, "NameLabel", BoardParts.FontSmall, DashTheme.TextDim, pad, y, inner, 20f).Content.Value = BoardLocale.BoardName.Resolve();
        y += 22f;
        var name = DashTextField.Attach(BoardParts.Box(_sheetContent, "Name", pad, y, inner, row), Parts.Regular, BoardParts.FontNote, KindName.Resolve(), 0);
        name.Text.Value = Caption.Value;
        name.SubmitOnBlur.Value = true;
        name.ReadOnly.Value = !write;
        name.EditingFinished += (_, words) => Rename(words);
        y += row + 14f;
        Parts.Label(_sheetContent, "WhoLabel", BoardParts.FontSmall, DashTheme.TextDim, pad, y, inner, 20f).Content.Value = BoardLocale.WhoMayWrite.Resolve();
        y += 22f;
        foreach (var who in new[] { BoardAccess.Everyone, BoardAccess.Builders, BoardAccess.OnlyOwner })
        {
            var words = who switch
            {
                BoardAccess.Builders => BoardLocale.Builders,
                BoardAccess.OnlyOwner => IsOwner(World?.LocalUser) || string.IsNullOrWhiteSpace(OwnerName.Value) || Access.Value != BoardAccess.OnlyOwner
                    ? BoardLocale.OnlyMe : BoardLocale.Only(OwnerName.Value),
                _ => BoardLocale.EveryoneHere,
            };
            var chip = Parts.Chip(_sheetContent, words, () => LetWrite(who), pad, y, inner, row);
            chip.Inner.Text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            SettingsUI.SetOffsets(SettingsUI.Rect(chip.Inner.Text.Slot), new float2(14f, 0f), new float2(-14f, 0f));
            chip.Paint(on: Access.Value == who, can: manage || Access.Value == who);
            y += row + 6f;
        }
        if (!manage)
            Parts.Words(_sheetContent, "Note", BoardParts.FontSmall, DashTheme.TextDim, pad, y, inner, noteHeight).Content.Value = BoardLocale.ManagedBy.Resolve();
    }

    private void Rename(string words)
    {
        words = (words ?? string.Empty).Trim();
        if (words == Caption.Value || !Allowed())
            return;
        try
        {
            using (UseOf(this))
                Caption.Value = words;
        }
        catch (UnauthorizedAccessException)
        {
            TellRefused(BoardLocale.NotYourRole);
        }
    }

    private protected void Offer(LocaleText words, BoardStep? step)
    {
        if (step == null || _content is not { IsDestroyed: false } content)
            return;
        _toastStep = step;
        _toastLeft = ToastTime;
        if (_toast is { IsDestroyed: false })
            _toast.Destroy();
        string said = words.Resolve(), undo = BoardLocale.Undo.Resolve();
        float press = MathF.Max(90f, BoardChip.Wide(Parts, undo, icon: true));
        float wide = MathF.Min(_built.x - BoardParts.Pad * 2f, Parts.Width(said, BoardParts.FontNote) + press + 50f);
        _toast = Over(content, "Undo", (_built.x - wide) * 0.5f, _built.y - BoardParts.Pad - 50f, wide, 50f, 2);
        var on = On(_toast, 3);
        Parts.Label(on, "Said", BoardParts.FontNote, DashTheme.Text, 14f, 0f, wide - press - 34f, 50f).Content.Value = said;
        Parts.Chip(on, "UndoButton", undo, TakeBack, wide - press - 8f, 8f, press, 34f).With("undo").Paint(on: true, can: true);
    }

    private void TakeBack()
    {
        if (_toast is { IsDestroyed: false })
            _toast.ActiveSelf.Value = false;
        if (_toastStep is not { } step)
            return;
        _toastStep = null;
        // if its still the last thing done it goes back through the normal undo so redo knows it. with something newer on top
        // only this one gets put back
        var manager = UndoManager.ForLocalUser(World);
        if (manager != null && ReferenceEquals(manager.CurrentBatch, step))
            manager.Undo();
        else if (step.Undo())
            manager?.Record(step.Turned());
    }
}
