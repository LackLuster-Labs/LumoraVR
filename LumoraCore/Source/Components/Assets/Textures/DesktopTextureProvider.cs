// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Desktop;

namespace Lumora.Core.Components.Assets;

// Layer -1 is the pointer. userspace only, in a shared world a camera plus a script could read the picture back -xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DesktopTextureProvider : DynamicAssetProvider<DesktopTexture>
{
    // DesktopDisplay.Key of the monitor
    public readonly Sync<string> Display;
    public readonly Sync<int> Layer;

    private DesktopTexture? _hooked;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Slot);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Slot);

    public DesktopTextureProvider()
    {
        Display = new Sync<string>(this, string.Empty);
        Layer = new Sync<int>(this, 0);
    }

    protected override void OnAssetCreated(DesktopTexture asset)
    {
        Detach();
        _hooked = asset;
        asset.FrameChanged += HandleFrameChanged;
    }

    protected override void UpdateAsset(DesktopTexture asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        asset.Bind(ResolveSource(), Layer.Value);
    }

    protected override void OnAssetCleared() => Detach();

    public override void OnDestroy()
    {
        Detach();
        base.OnDestroy();
    }

    private IDesktopFrameSource? ResolveSource()
    {
        if (!IsExecutionAllowed || !DesktopPlatform.IsSupported)
            return null;
        var world = World;
        if (world == null || world != Lumora.Core.Engine.Current?.WorldManager?.UserspaceWorld)
            return null;
        return DesktopCaptures.Get(Display.Value);
    }

    private void Detach()
    {
        if (_hooked == null)
            return;
        _hooked.FrameChanged -= HandleFrameChanged;
        _hooked = null;
    }

    private void HandleFrameChanged(DesktopTexture asset)
    {
        RunSynchronously(() =>
        {
            if (IsDestroyed || !ReferenceEquals(asset, Asset))
                return;
            AssetUpdated();
        });
    }
}
