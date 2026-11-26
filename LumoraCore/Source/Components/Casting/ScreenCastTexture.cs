// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Desktop;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components.Casting;

// Each peer binds its own decoded stream; the sharer binds the outgoing picture.
[ComponentCategory("Assets/Textures")]
public sealed class ScreenCastTexture : DynamicAssetProvider<DesktopTexture>
{
    public readonly SyncRef<ScreenCastStream> Stream;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Clamp);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Clamp);

    private DesktopTexture? _hooked;
    private IDesktopFrameSource? _bound;

    public ScreenCastTexture()
    {
        Stream = new SyncRef<ScreenCastStream>(this);
    }

    // the stream's sender or receiver turns up a few frames after the stream does
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_hooked != null && !ReferenceEquals(Source(), _bound))
            MarkChangeDirty();
    }

    private IDesktopFrameSource? Source() => Stream.Target is { IsDestroyed: false } stream ? stream.Picture : null;

    protected override void OnAssetCreated(DesktopTexture asset)
    {
        Detach();
        _hooked = asset;
        asset.FrameChanged += HandleFrameChanged;
    }

    protected override void UpdateAsset(DesktopTexture asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        _bound = Source();
        asset.Bind(_bound, 0);
    }

    protected override void OnAssetCleared() => Detach();

    public override void OnDestroy()
    {
        Detach();
        base.OnDestroy();
    }

    private void Detach()
    {
        if (_hooked == null)
            return;
        _hooked.FrameChanged -= HandleFrameChanged;
        _hooked = null;
        _bound = null;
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
