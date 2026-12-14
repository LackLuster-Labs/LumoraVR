// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Input;

public class Keyboard : InputDevice
{
    private HashSet<Key> _pressedKeys = new HashSet<Key>();
    private HashSet<Key> _justPressedKeys = new HashSet<Key>();
    private HashSet<Key> _justReleasedKeys = new HashSet<Key>();
    private string _typedText = string.Empty;

    public Keyboard()
    {
    }

    public bool IsKeyPressed(Key key)
    {
        return _pressedKeys.Contains(key);
    }

    public bool IsKeyJustPressed(Key key)
    {
        return _justPressedKeys.Contains(key);
    }

    public bool IsKeyJustReleased(Key key)
    {
        return _justReleasedKeys.Contains(key);
    }

    public string GetTypedText()
    {
        return _typedText;
    }

    public void UpdateFromDriver(HashSet<Key> newPressedKeys, string typedText)
    {
        _justPressedKeys.Clear();
        _justReleasedKeys.Clear();

        foreach (var key in newPressedKeys)
        {
            if (!_pressedKeys.Contains(key))
            {
                _justPressedKeys.Add(key);
            }
        }

        foreach (var key in _pressedKeys)
        {
            if (!newPressedKeys.Contains(key))
            {
                _justReleasedKeys.Add(key);
            }
        }

        _pressedKeys = new HashSet<Key>(newPressedKeys);
        _typedText = typedText ?? string.Empty;
    }

    public void ClearFrameInput()
    {
        _justPressedKeys.Clear();
        _justReleasedKeys.Clear();
        _typedText = string.Empty;
    }
}