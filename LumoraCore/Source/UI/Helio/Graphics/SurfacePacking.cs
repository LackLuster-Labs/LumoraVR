// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Phos;

namespace Helio.UI;

// Workers build mesh data; main thread swaps it in. Missing builders or null results fall back to main-thread conversion/upload.
public interface IChunkMeshBuilder
{
    // graphics worker, these submeshes of mesh as surfaces in this order. null when it cant take this mesh
    object? Build(PhosMesh mesh, IReadOnlyList<PhosTriangleSubmesh> order);

    // a build nobody will show, from any thread
    void Drop(object built);
}

public static class SurfacePacking
{
    public static IChunkMeshBuilder? Builder { get; set; }

    internal static void Drop(object? built)
    {
        if (built != null)
            Builder?.Drop(built);
    }
}
