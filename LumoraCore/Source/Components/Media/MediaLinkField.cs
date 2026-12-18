// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// the button pastes and plays the clipboard while the field is empty, with something typed it plays that
internal sealed class MediaLinkField
{
    public const float Height = 52f;
    private const float Between = 10f;

    public readonly TextInput Input;

    private readonly BoardParts _parts;
    private readonly Func<string, bool> _play;
    private readonly RectTransform _field;
    private readonly RectTransform _button;
    private readonly Text _text;
    private readonly MediaPaint _paint;
    private readonly Text _words;
    private readonly Image _icon;
    private readonly Text _note;
    private readonly Text? _hint;
    private readonly LocaleText _hintWords;
    private readonly RoundedPanel _plate;
    private string _laidFor = string.Empty;

    public bool Typing => Input.IsFocused;

    // play returns false when the words are no link. errors replace the hint, without a hint they go under the field
    public MediaLinkField(BoardParts parts, MediaPaint paint, Slot host, Func<string, bool> play, Text? hint = null, LocaleText hintWords = default)
    {
        _parts = parts;
        _paint = paint;
        _play = play;
        _hint = hint;
        _hintWords = hintWords;
        var field = SettingsUI.Fill(host, "Field");
        _field = SettingsUI.Rect(field);
        var well = SettingsUI.Panel(field, color.Transparent, color.White, 13f);
        well.OutlineThickness.Value = 1.5f;
        paint.Ink(well.Color, MediaLook.Well);
        paint.Ink(well.OutlineColor, MediaLook.CardRim);
        Input = field.AttachComponent<TextInput>();
        Input.Placeholder.Value = "https://";
        var text = _text = SettingsUI.Label(field, "Text", parts.Regular, 17f, MediaLook.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(16f, 2f), new float2(-14f, -2f));
        text.Ellipsis.Value = false;
        text.ClipToRect.Value = true;
        text.KeepCaretVisible.Value = true;
        text.CaretColor.Value = DashTheme.Accent;
        text.SelectionColor.Value = DashTheme.Accent.WithAlpha(0.35f);
        Input.EditingStarted += _ => Lay();
        Input.FocusLost += (_, _) => Lay();
        Input.EditingFinished += (_, words) => Take(words);
        Input.EditingChanged += (_, _) =>
        {
            Note(LocaleText.Empty);
            Lay();
        };

        var button = SettingsUI.Child(host, "Go", new float2(1f, 0f), float2.One, float2.Zero, float2.Zero);
        _button = SettingsUI.Rect(button);
        _plate = SettingsUI.Panel(button, color.Transparent, color.Transparent, 13f);
        paint.Ink(_plate.Color, DashTheme.Accent);
        var press = button.AttachComponent<Button>();
        press.Clicked += (_, _) => Press();
        press.HoverEntered += _ => paint.Ink(_plate.Color, DashTheme.AccentHover);
        press.HoverExited += _ => paint.Ink(_plate.Color, DashTheme.Accent);
        _icon = parts.Icon(button, "paste", color.White, 20f);
        _icon.HitTarget.Value = false;
        paint.Ink(_icon.Tint, color.White);
        _words = SettingsUI.FillLabel(button, "Words", parts.Strong, 17f, color.White, TextHorizontalAlignment.Left);
        _words.HitTarget.Value = false;
        paint.Ink(_words.Color, color.White);

        _note = SettingsUI.Label(host, "Note", parts.Regular, 14f, DashTheme.Negative, TextHorizontalAlignment.Center,
            float2.Zero, new float2(1f, 0f), new float2(0f, -30f), new float2(0f, -8f));
        paint.Ink(_note.Color, DashTheme.Negative);
        _note.Slot.ActiveSelf.Value = false;
        Lay();
    }

    private void Press()
    {
        string typed = Input.Text.Value ?? string.Empty;
        if (typed.Trim().Length > 0)
        {
            Take(typed);
            return;
        }
        string? copied = Engine.Current?.InputInterface?.ClipboardText?.GetText();
        if (string.IsNullOrWhiteSpace(copied))
            Note(MediaLocale.ClipboardEmpty);
        else
            Take(copied);
    }

    private void Take(string words)
    {
        if (string.IsNullOrWhiteSpace(words))
            return;
        if (!_play(words))
        {
            Note(MediaLocale.NotALink);
            return;
        }
        if (Input.IsFocused)
            Input.Cancel();
        Input.Text.Value = string.Empty;
        Note(LocaleText.Empty);
        Lay();
    }

    private void Note(LocaleText words)
    {
        bool show = !words.IsEmpty;
        if (_hint != null)
        {
            _hint.Content.Value = (show ? words : _hintWords).Resolve();
            _paint.Ink(_hint.Color, show ? DashTheme.Negative : MediaLook.Dim);
            return;
        }
        if (show)
            _note.Content.Value = words.Resolve();
        if (_note.Slot.ActiveSelf.Value != show)
            _note.Slot.ActiveSelf.Value = show;
    }

    public void Lay()
    {
        bool typed = !string.IsNullOrWhiteSpace(Input.Text.Value);
        _paint.Ink(_text.Color, typed || Input.IsFocused ? MediaLook.Text : MediaLook.Faint);
        string words = (typed ? MediaLocale.Load : MediaLocale.Paste).Resolve();
        string laid = words + typed + _parts.Generation;
        if (laid == _laidFor)
            return;
        _laidFor = laid;
        if (_words.Content.Value != words)
            _words.Content.Value = words;
        _parts.Draw(_icon, typed ? "media-play" : "paste");
        float wide = MathF.Ceiling(_parts.Width(words, 17f, strong: true)) + 2f;
        float width = wide + 20f + 9f + 44f;
        SettingsUI.SetOffsets(_button, new float2(-width, 0f), float2.Zero);
        SettingsUI.SetOffsets(_field, float2.Zero, new float2(-width - Between, 0f));
        var icon = SettingsUI.Rect(_icon.Slot);
        SettingsUI.SetAnchors(icon, new float2(0f, 0.5f), new float2(0f, 0.5f));
        SettingsUI.SetOffsets(icon, new float2(22f, -10f), new float2(42f, 10f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_words.Slot), new float2(51f, 0f), float2.Zero);
    }
}
