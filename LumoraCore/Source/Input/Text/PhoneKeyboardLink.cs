// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.UI;

namespace Lumora.Core.Input;

public interface IPhoneKeyboard
{
    // 0 while hidden
    int HeightPixels { get; }

    // caret is an index into text, maxLength under 1 is no limit
    void Show(string text, KeyboardFieldKind kind, int maxLength, int caret);

    void Hide();
}

// open secret fields blank but still forward Backspace from an empty keyboard
// clear retained text on focus loss; hiding the keyboard does not clear its memory - xlinka
public sealed class PhoneKeyboardLink
{
    private readonly IPhoneKeyboard _keyboard;
    private readonly PhoneTextFeed _feed = new();
    private TextInput? _field;
    private UserspaceDashboard? _dash;
    private IDashboardKeyInput? _screen;
    private int _screenField;
    private KeyboardFieldKind _shownKind;
    private bool _copyMayHoldText;

    public PhoneKeyboardLink(IPhoneKeyboard keyboard) => _keyboard = keyboard;

    public bool HasTarget => _field != null || _screen != null;

    public void TakeKey(PhoneKey key) => _feed.TakeKey(key);

    public void TakeCharacter(long unicode)
    {
        _copyMayHoldText = true;
        _feed.TakeCharacter(unicode);
    }

    // once a frame. tapped = pointer finger lifted since the last call
    public void Update(bool tapped)
    {
        var field = TextInput.Focused is { IsDestroyed: false } focused ? focused : null;
        UserspaceDashboard? dash = null;
        IDashboardKeyInput? screen = null;
        int screenField = 0;
        if (field == null)
        {
            dash = UserspaceDashboard.LocalInstance;
            if (dash is { IsDestroyed: false } && dash.KeyScreen is IDashboardKeyInput { HasFieldFocus: true } keys)
            {
                screen = keys;
                screenField = keys.FocusedField.Id;
            }
        }

        if (!ReferenceEquals(field, _field) || !ReferenceEquals(screen, _screen) || screenField != _screenField)
        {
            _feed.Clear();
            _field = field;
            _dash = screen != null ? dash : null;
            _screen = screen;
            _screenField = screenField;
            if (HasTarget)
                Open();
            else
                Close();
        }
        else if (HasTarget && tapped && _keyboard.HeightPixels <= 0)
        {
            Open();
        }
        else if (HasTarget && !_feed.HasKeys && IsStale())
        {
            Open();
        }

        if (_feed.HasKeys)
            ApplyKeys();
    }

    public void Close()
    {
        _feed.Clear();
        _field = null;
        _dash = null;
        _screen = null;
        _screenField = 0;
        if (_copyMayHoldText)
            _keyboard.Show(string.Empty, _shownKind, -1, 0);
        _copyMayHoldText = false;
        _keyboard.Hide();
    }

    private void Open()
    {
        var kind = KeyboardFieldKind.Text;
        string text = string.Empty;
        int length = 0;
        int max = 0;
        int caret = 0;
        if (_field != null)
        {
            kind = _field.Mask.Value ? KeyboardFieldKind.Password
                : _field.Multiline.Value ? KeyboardFieldKind.Multiline
                : KeyboardFieldKind.Text;
            max = _field.MaxLength.Value;
            length = _field.Text.Value?.Length ?? 0;
            if (!kind.IsSecret())
            {
                text = _field.Text.Value ?? string.Empty;
                caret = System.Math.Min(_field.CaretIndex, text.Length);
            }
        }
        else if (_screen != null)
        {
            var info = _screen.FocusedField;
            kind = info.Kind;
            max = info.MaxLength;
            length = info.Length;
            if (!kind.IsSecret())
            {
                text = _screen.CopyText ?? string.Empty;
                caret = text.Length;
            }
        }

        if (kind.IsSecret())
        {
            _feed.OpenedBlank(length);
            // keyboard copy starts empty so the limit is what's left. a full field still lets one through so it can be refused
            max = max > 0 ? System.Math.Max(1, max - length) : -1;
        }
        else
        {
            _feed.Opened(text);
            max = max > 0 ? max : -1;
        }
        _shownKind = kind;
        _copyMayHoldText = text.Length > 0;
        _keyboard.Show(text, kind, max, caret);
    }

    private bool IsStale()
    {
        if (_field != null)
        {
            string? text = _field.Text.Value;
            return _feed.Stale(_field.Mask.Value ? null : text ?? string.Empty, text?.Length ?? 0);
        }
        if (_screen == null)
            return false;
        var info = _screen.FocusedField;
        return _feed.Stale(info.Kind.IsSecret() ? null : _screen.CopyText ?? string.Empty, info.Length);
    }

    private void ApplyKeys()
    {
        if (_field != null)
        {
            var field = _field;
            field.World?.RunSynchronously(() =>
            {
                if (ReferenceEquals(_field, field))
                    _feed.Apply(field);
            });
        }
        else if (_screen != null && _dash != null)
        {
            var dash = _dash;
            var screen = _screen;
            dash.World?.RunSynchronously(() =>
            {
                if (ReferenceEquals(_screen, screen))
                    _feed.Apply(dash, screen);
            });
        }
    }

    // fields span on the window, false for world fields cos the strip covers those
    public bool TryFieldSpan(out float top, out float bottom)
    {
        if (_field != null)
            return KeyboardLift.TryRestingSpan(_field, out top, out bottom);
        top = bottom = 0f;
        return _screen != null && _screen.FocusedField.Slot is { } slot && KeyboardLift.TryRestingSpan(slot, out top, out bottom);
    }

    // strip text above the keyboard. false shows nothing, eg a screen secret
    // a masked TextInput shows bullets like the field itself
    public bool TryStrip(out string before, out string after, out bool hint)
    {
        before = after = string.Empty;
        hint = false;
        if (_field != null)
        {
            string text = _field.Text.Value ?? string.Empty;
            if (text.Length == 0)
            {
                after = _field.Placeholder.Value ?? string.Empty;
                hint = true;
                return true;
            }
            int caret = System.Math.Clamp(_field.CaretIndex, 0, text.Length);
            if (_field.Mask.Value)
                text = new string('•', text.Length);
            before = text.Substring(0, caret);
            after = text.Substring(caret);
            return true;
        }
        if (_screen == null || _screen.FocusedField.Kind.IsSecret())
            return false;
        before = _screen.CopyText ?? string.Empty;
        return true;
    }
}
