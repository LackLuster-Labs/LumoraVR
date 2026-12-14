// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

// copy runs off the main thread
public interface IClipboardImage
{
    // null when a picture can go on the clipboard on this machine, else a short reason to show
    string? Unavailable { get; }

    bool Copy(ClipboardPicture picture, out string? problem);
}
