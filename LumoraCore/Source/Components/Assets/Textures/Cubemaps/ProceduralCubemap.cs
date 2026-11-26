// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public abstract class ProceduralCubemap : DynamicAssetProvider<CubemapAsset>
{
    // pixels
    public readonly Sync<int> Size;

    public readonly Sync<bool> GenerateMipmaps;

    protected ProceduralCubemap()
    {
        Size = new Sync<int>(this, 128);
        GenerateMipmaps = new Sync<bool>(this, true);
    }

    // direction = unit vector in cubemap space. called from several threads at once so no mutable generator state
    protected abstract color Sample(CubemapFace face, in float3 direction);

    // snapshot whatever Sample reads before generation starts, sync fields read from worker threads race writes for
    // the whole generation
    protected virtual void PrepareSample() { }

    protected override void OnAssetCreated(CubemapAsset asset) { }

    protected override void UpdateAsset(CubemapAsset asset)
    {
        int size = System.Math.Clamp(Size.Value, CubemapAsset.MinFaceSize, CubemapAsset.MaxFaceSize);
        bool mipmaps = GenerateMipmaps.Value;

        PrepareSample();
        var faces = CubemapProjector.Generate(size, (face, dir) => Sample(face, in dir));
        asset.SetFaces(faces, size, mipmaps);
    }

    protected override void OnAssetCleared() { }
}
