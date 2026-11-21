// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// MeshIndex -1 concatenates the file and nonnegative indices select one mesh - xlinka
public sealed record MeshVariantDescriptor(
    float ImportScale,
    bool KeepReadable,
    int MeshIndex = -1,
    // unwelded, each triangles corners in the vertex colours for the wireframe material, PhosBarycentrics
    // its own variant so the same file can be worn plain and as wires side by side
    bool WireframeBarycentrics = false) : IAssetVariantDescriptor
{
    public static readonly MeshVariantDescriptor Default = new(ImportScale: 1.0f, KeepReadable: false);
}
