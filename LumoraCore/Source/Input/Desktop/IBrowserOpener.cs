// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// opens a web address in this machines own browser. only called after the user confirms and only with http or https,
// false when it couldnt be opened
public interface IBrowserOpener
{
    bool Open(Uri address);

    // a folder of ours in the system's file manager, on the desktop even when in a headset
    bool OpenFolder(string folder) => false;
}
