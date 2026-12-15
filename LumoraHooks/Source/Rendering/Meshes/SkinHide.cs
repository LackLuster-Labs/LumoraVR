// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// takes bones out of one meshs bind table. every hidden bind lands on the same point, on their own bones the triangles
// between two hidden ones would still be slivers -xlinka
internal static class SkinHide
{
    // bones = skeleton bones to hide. own = the hidden slots own bone, below 0 when it has none and the topmost of the
    // rest stands in, parents come first in a skeleton. into = what an earlier hide already took, first one keeps it
    internal static int[]? Anchor(int[] binds, List<int> bones, int own, int[]? into)
    {
        if (bones.Count == 0)
            return into;
        int anchor = own;
        var hidden = new HashSet<int>();
        foreach (int bone in bones)
        {
            hidden.Add(bone);
            if (own < 0 && (anchor < 0 || bone < anchor))
                anchor = bone;
        }
        for (int i = 0; i < binds.Length; i++)
        {
            if (!hidden.Contains(binds[i]))
                continue;
            if (into == null)
            {
                into = new int[binds.Length];
                System.Array.Fill(into, -1);
            }
            if (into[i] < 0)
                into[i] = anchor;
        }
        return into;
    }

    internal static (int[] Bones, Transform3D[] Poses) Binds(int[] bones, Transform3D[] poses, int[] anchors)
    {
        var worn = (int[])bones.Clone();
        var placed = (Transform3D[])poses.Clone();
        for (int i = 0; i < worn.Length && i < anchors.Length; i++)
        {
            if (anchors[i] < 0)
                continue;
            worn[i] = anchors[i];
            placed[i] = default;
        }
        return (worn, placed);
    }

    internal static bool Same(int[]? a, int[]? b)
        => ReferenceEquals(a, b) || a != null && b != null && System.MemoryExtensions.SequenceEqual<int>(a, b);
}
