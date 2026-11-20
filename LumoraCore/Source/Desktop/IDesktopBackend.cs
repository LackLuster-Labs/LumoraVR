// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Desktop;

public interface IDesktopBackend
{
    string Name { get; }

    IReadOnlyList<DesktopDisplay> Displays();

    DesktopCapture CreateCapture(DesktopDisplay display);

    // null when the desktop can be seen but not driven
    IDesktopInput? Input { get; }

    string? Status => null;

    // user went back to the desktop, only from here can a permission prompt come back
    void Retry()
    {
    }
}
