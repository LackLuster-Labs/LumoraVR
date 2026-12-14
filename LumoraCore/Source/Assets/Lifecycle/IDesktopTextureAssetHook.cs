// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Desktop;

namespace Lumora.Core.Assets;

// update the same GPU texture on main so existing material bindings remain valid - xlinka
public interface IDesktopTextureAssetHook : ITextureAssetHook
{
    // null source stops pulling, the last frame stays up
    void Bind(IDesktopFrameSource? source, int layer);

    // fires when the texture object to bind changes, mostly the first frame, not on new pixels
    event Action TextureChanged;

    // offscreen capture polls this since pixels changing in place never touch a mesh
    int Uploads { get; }
}
