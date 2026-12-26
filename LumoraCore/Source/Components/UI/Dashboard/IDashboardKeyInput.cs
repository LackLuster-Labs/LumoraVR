// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

public interface IDashboardKeyInput
{
    // VR keyboard shows on field focus, never on the screen merely accepting keys -xlinka
    bool HasFieldFocus { get; }

    // null = no copyable field
    string? CopyText => null;

    // focused field for outside keyboards, a phone keyboard needs which field, its kind and whether it's a password
    Lumora.Core.Input.KeyboardField FocusedField => default;

    bool ConsumeChar(char c);
    bool ConsumeBackspace();
    bool ConsumeEnter();
    bool ConsumeEscape();

    // keys an inline field ignores, for screens that drive something bigger like desktop
    bool ConsumeKey(DashboardKey key) => false;

    // keyboard dismissed by hand. a screen with its own focus flag must clear it here or the keyboard pops straight back up
    void ReleaseFieldFocus()
    {
    }
}

public enum DashboardKey
{
    Tab,
    Left,
    Right,
    Up,
    Down,
    Copy,
    Paste,
    TabBack,
    // ctrl + backspace, a screen that doesnt take it gets a plain backspace
    DeleteWord,
    SelectAll,
}
