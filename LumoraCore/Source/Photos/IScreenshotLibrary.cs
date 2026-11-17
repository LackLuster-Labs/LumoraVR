// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;

namespace Lumora.Core.Photos;

// done gets the library's result later, main thread
public interface IScreenshotLibrary
{
    void Add(byte[] image, ImageEncoding encoding, Action<bool>? done);
}
