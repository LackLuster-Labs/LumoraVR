// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Desktop;

namespace Lumora.Core.Assets;

// the capture hook owns and updates the GPU texture - xlinka
public sealed class DesktopTexture : TextureAsset
{
    private IDesktopTextureAssetHook? _desktopHook;

    // main thread. fires when the texture object changed, bindings have to fetch it again
    public event Action<DesktopTexture>? FrameChanged;

    private IDesktopTextureAssetHook? DesktopHook
    {
        get
        {
            if (_desktopHook == null && Hook is IDesktopTextureAssetHook hook)
            {
                _desktopHook = hook;
                hook.TextureChanged += OnHookTextureChanged;
            }
            return _desktopHook;
        }
    }

    public void Bind(IDesktopFrameSource? source, int layer) => DesktopHook?.Bind(source, layer);

    // see IDesktopTextureAssetHook.Uploads
    public int Uploads => DesktopHook?.Uploads ?? 0;

    private void OnHookTextureChanged()
    {
        Version++;
        FrameChanged?.Invoke(this);
    }

    public override void Unload()
    {
        if (_desktopHook != null)
        {
            _desktopHook.TextureChanged -= OnHookTextureChanged;
            _desktopHook.Bind(null, 0);
            _desktopHook = null;
        }
        base.Unload();
    }
}
