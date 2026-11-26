// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// Slices run left-to-right, then top-to-bottom. Slice dimensions are image dimensions divided by Columns/Rows; texels are used as stored.
[ComponentCategory("Assets/Volume Textures")]
public sealed class SlicedVolumeTexture : ProceduralVolumeTexture
{
    public readonly AssetRef<TextureAsset> Texture;

    [Range(1, 64, "F0")]
    public readonly Sync<int> Columns;

    [Range(1, 64, "F0")]
    public readonly Sync<int> Rows;

    // 0 = every tile, set it when the sheet's last row is partly empty
    public readonly Sync<int> Slices;

    public SlicedVolumeTexture()
    {
        Texture = new AssetRef<TextureAsset>(this);
        Columns = new Sync<int>(this, 8);
        Rows = new Sync<int>(this, 8);
        Slices = new Sync<int>(this, 0);
    }

    protected override Func<Task<VolumeTexels?>>? PrepareBuild(out object key, out bool srgb)
    {
        var picture = Texture.Asset;
        int columns = Columns.Value;
        int rows = Rows.Value;
        int slices = Slices.Value;
        srgb = picture is { PixelFormat: not TextureFormatKind.RGBA16F } && (picture.Metadata?.SRgb ?? true);
        if (picture == null || !picture.CanReadPixels)
        {
            key = (picture, -1, 0, 0, 0);
            return null;
        }
        key = (picture, picture.Version, columns, rows, slices);
        return async () =>
        {
            var pixels = await picture.GetPixelsAsync().ConfigureAwait(false);
            return pixels == null ? null : VolumeSheetReader.Cut(pixels, columns, rows, slices);
        };
    }
}
