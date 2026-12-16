// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

internal sealed class SharedField : ILineHolder
{
    private readonly SharedText _shared;
    private readonly Text _hint;
    private int _pressed;

    public readonly TextInput Input;
    public readonly Text Text;

    // enter or down, moves on to whatever comes after the field
    public Action? Onward;

    public SharedField(WritingSurface surface, Slot slot, BoardParts parts, float size, string hint, bool strong, bool boxed)
    {
        _shared = new SharedText(surface, Moved);
        if (boxed)
            SettingsUI.Panel(slot, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        (Input, Text) = Field(slot, strong ? parts.Strong : parts.Regular, size, boxed ? 10f : 2f);
        slot.AttachComponent<Mask>().ShowShape.Value = boxed;
        Text.KeepCaretVisible.Value = true;
        _hint = Hint(slot, strong ? parts.Strong : parts.Regular, size, hint, boxed ? 10f : 2f);
        Input.Lines = this;
        Input.EditingChanged += (_, value) => { _shared.Type(value); Paint(); };
        Input.FocusLost += (_, _) => { _shared.Flush(); _shared.NewSession(); Paint(); };
        Input.EditingStarted += _ => Paint();
        Input.Pressed += context =>
        {
            if (!Input.IsFocused)
                return;
            _pressed = At(context);
            Input.SelectRange(_pressed, _pressed);
        };
        Input.Dragged += context =>
        {
            if (Input.IsFocused)
                Input.SelectRange(_pressed, At(context));
        };
    }

    public static (TextInput Input, Text Text) Field(Slot slot, Lumora.Core.Components.Assets.FontProvider font, float size, float inset)
    {
        var input = slot.AttachComponent<TextInput>();
        var text = SettingsUI.Label(slot, "Text", font, size, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(inset, 0f), new float2(-inset, 0f));
        text.Ellipsis.Value = false;
        text.RichText.Value = false;
        text.HitTarget.Value = false;
        text.CaretColor.Value = DashTheme.Text;
        text.SelectionColor.Value = DashTheme.Accent.WithAlpha(0.35f);
        return (input, text);
    }

    // our own hint label, a fields built in placeholder pisses off the moment the caret lands
    public static Text Hint(Slot slot, Lumora.Core.Components.Assets.FontProvider font, float size, string words, float inset)
    {
        var text = SettingsUI.Label(slot, "Hint", font, size, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(inset, 0f), new float2(-inset, 0f), shrinkToFit: true);
        text.HitTarget.Value = false;
        text.Content.Value = words;
        return text;
    }

    private int At(UIInteractionContext context) => System.Math.Max(0, Text.IndexAt(context.PointIn(Text.Slot)));

    public bool Focused => !Input.IsDestroyed && Input.IsFocused;

    public void Bind(BoardEntry? entry, Sync<string>? field, LocaleText step)
    {
        _shared.Bind(entry, field, step);
        if (Input.Text.Value != _shared.Shown)
            Input.Text.Value = _shared.Shown;
        Paint();
    }

    public void Swap(BoardEntry entry, Sync<string> field) => _shared.Swap(entry, field);

    public void Let(bool write)
    {
        if (Input.ReadOnly.Value == write)
            Input.ReadOnly.Value = !write;
    }

    public void Update() => _shared.Update();

    public void LetGo() => _shared.Unbind();

    public void Drop()
    {
        _shared.Flush();
        _shared.Unbind();
    }

    private void Moved(string old, string now)
    {
        if (Input.IsDestroyed)
            return;
        int caret = TextMerge.Follow(old, now, Input.CaretIndex);
        int anchor = Input.SelectionAnchor is >= 0 and var from ? TextMerge.Follow(old, now, from) : caret;
        Input.Text.Value = now;
        if (Input.IsFocused)
            Input.SelectRange(anchor, caret);
        Paint();
    }

    private void Paint()
    {
        if (Text.IsDestroyed)
            return;
        bool empty = string.IsNullOrEmpty(Input.Text.Value);
        var side = !empty && LineSheet.RightToLeft(Input.Text.Value) ? TextHorizontalAlignment.Right : TextHorizontalAlignment.Left;
        if (Text.HorizontalAlignment.Value != side)
            Text.HorizontalAlignment.Value = side;
        if (_hint.Slot.ActiveSelf.Value != empty)
            _hint.Slot.ActiveSelf.Value = empty;
        if (Input.Slot.GetComponent<RoundedPanel>() is { } panel)
            SettingsUI.SetPaint(panel, DashTheme.Field, Input.IsFocused ? DashTheme.Accent : DashTheme.Outline);
    }

    public bool Leave(TextInput field, LineExit exit)
    {
        if (exit is not (LineExit.Enter or LineExit.Down) || Onward == null)
            return false;
        Onward();
        return true;
    }

    public bool Paste(TextInput field, string text) => false;
}
