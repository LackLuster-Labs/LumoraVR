// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Godot.Hooks;

// include every texture AvatarFallbackMaterial.Read may sample so switches can draw immediately - xlinka
internal static class AvatarFallbackReads
{
    private static readonly string[] Pictures =
    {
        "_MainTex", "_AlphaMask", "_Matcap",
        "_EmissionMap", "_EmissionMask", "_EmissionMap1", "_EmissionMask1",
        "_EmissionMap2", "_EmissionMask2", "_EmissionMap3", "_EmissionMask3",
    };

    public static void Add(HashSet<string> into)
    {
        foreach (var name in Pictures)
            into.Add(name);
    }
}
