// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Desktop;

public enum DesktopButton
{
    Left,
    Right,
    Middle,
}

public enum DesktopKey
{
    Backspace,
    Tab,
    Enter,
    Escape,
    Left,
    Right,
    Up,
    Down,
    Start,
    Copy,
    Paste,
}

public interface IDesktopInput
{
    // one wheel detent
    public const int WheelStep = 120;

    bool MoveTo(int x, int y);

    bool Button(DesktopButton button, bool down);

    // delta in WheelStep units per detent, positive scrolls up or right
    bool Wheel(int delta, bool horizontal);

    // characters, not keys, so the machine's keyboard layout doesn't matter
    bool Type(string text);

    bool Press(DesktopKey key);

    bool TryGetCursor(out int x, out int y);

    bool OwnWindowFocused();
}
