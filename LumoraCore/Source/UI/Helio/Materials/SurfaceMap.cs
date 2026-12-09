// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;

namespace Helio.UI;

public readonly struct SurfaceMap : IEquatable<SurfaceMap>
{
    public readonly IAssetProvider<MaterialAsset>? Material;
    public readonly IAssetProvider<MaterialPropertyBlockAsset>? PropertyBlock;

    public IAssetProvider<MaterialAsset>? MappedMaterial
    {
        get
        {
            if (Material == null || Material.IsDestroyed)
            {
                return null;
            }
            return Material;
        }
    }

    public IAssetProvider<MaterialPropertyBlockAsset>? MappedBlock
    {
        get
        {
            if (PropertyBlock == null || PropertyBlock.IsDestroyed)
            {
                return null;
            }
            return PropertyBlock;
        }
    }

    public SurfaceMap(IAssetProvider<MaterialAsset>? material)
    {
        Material = material;
        PropertyBlock = null;
    }

    public SurfaceMap(IAssetProvider<MaterialAsset>? material, IAssetProvider<MaterialPropertyBlockAsset>? propertyBlock)
    {
        Material = material;
        PropertyBlock = propertyBlock;
    }

    public bool Equals(SurfaceMap other)
    {
        return Material == other.Material
            && PropertyBlock == other.PropertyBlock;
    }

    public override bool Equals(object? obj) => obj is SurfaceMap other && Equals(other);

    public override int GetHashCode()
    {
        return HashCode.Combine(Material, PropertyBlock);
    }

    public static bool operator ==(SurfaceMap left, SurfaceMap right) => left.Equals(right);
    public static bool operator !=(SurfaceMap left, SurfaceMap right) => !left.Equals(right);
}
