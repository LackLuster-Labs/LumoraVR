// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// load options go out as the variant descriptor, same URL plus same options share one mesh
[ComponentCategory("Assets")]
public class MeshProvider : StaticAssetProvider<MeshDataAsset>, Lumora.Core.Components.Meshes.IMeshSource
{
    // keeps the CPU copy after GPU upload, for physics or runtime edits
    public readonly Sync<bool> KeepReadable;

    public readonly Sync<float> ImportScale;

    // -1 = whole file as one mesh, 0 and up = only that mesh, so a multi-mesh model can be one asset per mesh with
    // its own material
    public readonly Sync<int> MeshIndex;

    // unwelds and writes each triangle's corners into the vertex colours for the wireframe material
    // costs the mesh its vertex sharing and its own vertex colours
    public readonly Sync<bool> WireframeBarycentrics;

    public MeshProvider()
    {
        KeepReadable = new Sync<bool>(this, false);
        ImportScale = new Sync<float>(this, 1.0f);
        MeshIndex = new Sync<int>(this, -1);
        WireframeBarycentrics = new Sync<bool>(this, false);
    }

    protected override bool ParkedOnArrival => Components.Avatar.AvatarBudget.ParkedFor(Slot);

    protected override IAssetVariantDescriptor? GetVariantDescriptor() =>
        new MeshVariantDescriptor(ImportScale.Value, KeepReadable.Value, MeshIndex.Value, WireframeBarycentrics.Value);
}
