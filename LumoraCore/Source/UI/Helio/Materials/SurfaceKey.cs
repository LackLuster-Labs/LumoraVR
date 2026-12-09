// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Helio.UI;

public enum StencilRole : byte
{
    None = 0,
    Write = 1,
    Test = 2,
}

public readonly struct SurfaceKey : IEquatable<SurfaceKey>
{
    public readonly IAssetProvider<MaterialAsset>? BaseMaterial;
    public readonly object? Key;
    public readonly SurfaceMapper? Mapper;
    public readonly Rect? ClipRect;
    public readonly StencilRole Stencil;

    public SurfaceKey(IAssetProvider<MaterialAsset>? baseMaterial, object? key, SurfaceMapper? mapper, Rect? clipRect = null, StencilRole stencil = StencilRole.None)
    {
        BaseMaterial = baseMaterial;
        Key = key;
        Mapper = mapper;
        ClipRect = clipRect;
        Stencil = stencil;
    }

    public bool Equals(SurfaceKey other)
    {
        return BaseMaterial == other.BaseMaterial
            && Key == other.Key
            && Mapper == other.Mapper
            && Nullable.Equals(ClipRect, other.ClipRect)
            && Stencil == other.Stencil;
    }

    public override bool Equals(object? obj) => obj is SurfaceKey other && Equals(other);

    public override int GetHashCode()
    {
        return HashCode.Combine(BaseMaterial, Key, Mapper, ClipRect, Stencil);
    }

    public static bool operator ==(SurfaceKey left, SurfaceKey right) => left.Equals(right);
    public static bool operator !=(SurfaceKey left, SurfaceKey right) => !left.Equals(right);
}
