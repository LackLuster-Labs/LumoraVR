// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Components.UI;

namespace Lumora.Core.Input;

public enum PhoneKey
{
    Character,
    Backspace,
    Delete,
    Enter,
    Left,
    Right,
    ShiftEnter,
}

// phone Backspace counts UTF-16 units so consume surrogate-pair duplicates without deleting another character
// refresh the retained keyboard copy after field changes and keep only secret-text length - xlinka
public sealed class PhoneTextFeed
{
    private readonly List<(PhoneKey Key, int Character)> _keys = new();
    private char _high;
    private int _owedBackspaces;
    // keyboard copy, null for a secret, length only
    private string? _held = string.Empty;
    private int _heldLength;
    private bool _showAgain;

    public bool HasKeys => _keys.Count > 0;

    public void Clear()
    {
        _keys.Clear();
        _high = '\0';
        _owedBackspaces = 0;
        _showAgain = false;
    }

    // keyboard was just shown with this text
    public void Opened(string? text)
    {
        Clear();
        _held = text ?? string.Empty;
        _heldLength = _held.Length;
    }

    // keyboard was just blanked for a secret of this length
    public void OpenedBlank(int length)
    {
        Clear();
        _held = null;
        _heldLength = length;
    }

    public void TakeKey(PhoneKey key)
    {
        _high = '\0';
        _keys.Add((key, 0));
    }

    public void TakeCharacter(long unicode)
    {
        if (unicode is >= 0xD800 and <= 0xDBFF)
        {
            _high = (char)unicode;
            return;
        }
        if (unicode is >= 0xDC00 and <= 0xDFFF)
        {
            if (_high != '\0')
                _keys.Add((PhoneKey.Character, char.ConvertToUtf32(_high, (char)unicode)));
            _high = '\0';
            return;
        }
        _high = '\0';
        if (unicode >= 32 && unicode != 127 && unicode <= 0x10FFFF && Rune.IsValid((int)unicode))
            _keys.Add((PhoneKey.Character, (int)unicode));
    }

    // call from inside the field's world
    public void Apply(TextInput field)
    {
        for (int i = 0; i < _keys.Count; i++)
        {
            if (field.IsDestroyed || !field.IsFocused)
                break;
            var (key, character) = _keys[i];
            if (TakeOwed(key))
                continue;
            switch (key)
            {
                case PhoneKey.Character:
                    field.TypeString(char.ConvertFromUtf32(character));
                    break;
                case PhoneKey.Backspace:
                    int before = field.Text.Value?.Length ?? 0;
                    field.PressBackspace();
                    Owe(before, field.Text.Value?.Length ?? 0);
                    break;
                case PhoneKey.Delete:
                    field.PressDelete();
                    break;
                case PhoneKey.Enter:
                case PhoneKey.ShiftEnter:
                    bool shift = key == PhoneKey.ShiftEnter;
                    if (!field.BreaksLine(shift))
                    {
                        _showAgain = true;
                        field.PressEnter(shift);
                        continue;
                    }
                    field.PressEnter(shift);
                    break;
                case PhoneKey.Left:
                    field.MoveCaretBy(-1);
                    continue;
                case PhoneKey.Right:
                    field.MoveCaretBy(1);
                    continue;
            }
            Heard(field.Mask.Value ? null : field.Text.Value ?? string.Empty, field.Text.Value?.Length ?? 0);
        }
        _keys.Clear();
    }

    // dash screen field, same path as the hardware keys
    public void Apply(UserspaceDashboard dash, IDashboardKeyInput screen)
    {
        for (int i = 0; i < _keys.Count; i++)
        {
            if (dash.IsDestroyed || !ReferenceEquals(dash.KeyScreen, screen) || !screen.HasFieldFocus)
                break;
            var (key, character) = _keys[i];
            if (TakeOwed(key))
                continue;
            int before = screen.FocusedField.Length;
            switch (key)
            {
                case PhoneKey.Character:
                    foreach (char unit in char.ConvertFromUtf32(character))
                        dash.FeedSearchChar(unit);
                    // refused, keyboard copy has a char the field doesnt so the next Backspace would eat a real one
                    if (screen.FocusedField.Length == before)
                        _showAgain = true;
                    break;
                case PhoneKey.Backspace:
                    dash.FeedSearchBackspace();
                    Owe(before, screen.FocusedField.Length);
                    break;
                case PhoneKey.Enter:
                case PhoneKey.ShiftEnter:
                    _showAgain = true;
                    dash.FeedEnter();
                    continue;
                default:
                    continue;
            }
            var field = screen.FocusedField;
            Heard(field.Kind.IsSecret() ? null : screen.CopyText ?? string.Empty, field.Length);
        }
        _keys.Clear();
    }

    private bool TakeOwed(PhoneKey key)
    {
        if (key != PhoneKey.Backspace)
        {
            _owedBackspaces = 0;
            return false;
        }
        if (_owedBackspaces <= 0)
            return false;
        _owedBackspaces--;
        return true;
    }

    private void Owe(int before, int after) => _owedBackspaces = System.Math.Max(0, before - after - 1);

    private void Heard(string? text, int length)
    {
        if (_held != null)
            _held = text ?? string.Empty;
        _heldLength = length;
    }

    // focused field differs from the keyboard copy, or Enter took the keyboard's focus
    public bool Stale(string? text) => Stale(text, text?.Length ?? 0);

    // text null for a secret, compared by length
    public bool Stale(string? text, int length)
        => _showAgain || (_held != null && text != null ? !string.Equals(text, _held, System.StringComparison.Ordinal) : length != _heldLength);
}
