// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Assets;

[ComponentCategory("Assets")]
public sealed class TextureSizeDriver : Component
{
    public readonly SyncRef<ImageProvider> Source = new();
    public readonly SyncRef<QuadMesh> Target = new();
    public readonly SyncRef<BoxCollider> ColliderTarget = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxSide = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ColliderDepth = new();

    private int _lastWidth;
    private int _lastHeight;
    private float _lastMaxSide;
    private bool _hasApplied;

    public override void OnInit()
    {
        base.OnInit();
        MaxSide.Value       = 1f;
        ColliderDepth.Value = 0.02f;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var provider = Source.Target;
        var quad = Target.Target;
        if (provider == null || quad == null)
            return;

        // animated textures use one frame's shape at the file's own size, so a peer whose cap shrank the sheet gets
        // the same quad
        var asset = provider.Asset;
        if (asset == null || asset.FrameWidth <= 0 || asset.FrameHeight <= 0)
            return;
        int width = asset.FrameWidth;
        int height = asset.FrameHeight;

        float maxSide = MaxSide.Value;
        if (_hasApplied &&
            width == _lastWidth &&
            height == _lastHeight &&
            System.Math.Abs(maxSide - _lastMaxSide) < 0.0001f)
        {
            return;
        }

        float aspect = (float)width / height;
        float2 size = aspect >= 1f
            ? new float2(maxSide * aspect, maxSide)
            : new float2(maxSide, maxSide / aspect);

        SetShared(quad.Size, size);

        var collider = ColliderTarget.Target;
        if (collider != null)
        {
            SetShared(collider.Size, new float3(size.x, size.y, System.Math.Max(0.001f, ColliderDepth.Value)));
        }

        _lastWidth = width;
        _lastHeight = height;
        _lastMaxSide = maxSide;
        _hasApplied = true;
    }

    // every machine works out the same size from the same picture, so only one that may change the field writes it and
    // the rest take it from there. a print in someone else's hand got refused and logged on everyone else - xlinka
    private static void SetShared<T>(Sync<T> field, T value)
    {
        if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(field.Value, value) && field.IsWriteAllowedQuietly())
            field.Value = value;
    }
}
