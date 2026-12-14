// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

internal static class UnityBakedUv
{
    public static void TryApply(UnityWorldRenderer renderer, UnityNode? saved, List<string> notes)
    {
        if (saved == null || renderer.Mesh is not { } original) return;
        try
        {
            // baked atlases require UV2 and UV0 cannot substitute for it - xlinka
            var uv = UnityMeshAsset.ReadUv2(saved, original.VertexCount);
            if (uv == null) return;
            var processed = UnityMeshAsset.Read(saved);
            if (processed != null)
            {
                for (int i = 0; i < original.VertexCount; i++)
                    if ((processed.RawPositions[i] - original.RawPositions[i]).LengthSquared > .000001f
                        && (processed.RawPositions[i] - original.RawPositions[i] * renderer.Unit).LengthSquared > .000001f)
                    {
                        notes.Add("A saved UV mesh has a different vertex order; its UV2 was not applied to the source mesh.");
                        return;
                    }
            }
            // renderers can share a mesh with different baked streams so clone before applying UV2 - xlinka
            var copy = PhosMeshSerializer.Deserialize(PhosMeshSerializer.Serialize(original));
            copy.HasUV1s = true;
            for (int i = 0; i < uv.Length; i++) copy.SetUV(1, i, uv[i]);
            renderer.Piece = null;
            renderer.Loaded = copy;
            notes.Add("Recovered baked UV2 from the saved Unity mesh/vertex stream.");
        }
        catch (Exception e) { notes.Add($"Saved baked UV2 could not be read: {e.Message}"); }
    }
}
