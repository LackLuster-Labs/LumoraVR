// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Math/Vectors/Vector From List", Description = "Packs list items from start on, 0 first, into vectors: xy takes two, xyz three, xyzw four. An item past the end or before 0, or no list at all, reads 0.",
    Keywords = "list to vector, array to vector, float4 from list, pack, slice, spectrum, bands")]
public sealed class VectorFromList : ReadNode
{
    public static void Run(ScriptList<float>? list, int start, out float2 xy, out float3 xyz, out float4 xyzw)
    {
        float x = At(list, start, 0), y = At(list, start, 1), z = At(list, start, 2), w = At(list, start, 3);
        xy = new float2(x, y);
        xyz = new float3(x, y, z);
        xyzw = new float4(x, y, z, w);
    }

    public static void Run(ScriptList<int>? list, int start, out int2 xy, out int3 xyz, out int4 xyzw)
    {
        int x = At(list, start, 0), y = At(list, start, 1), z = At(list, start, 2), w = At(list, start, 3);
        xy = new int2(x, y);
        xyz = new int3(x, y, z);
        xyzw = new int4(x, y, z, w);
    }

    private static T? At<T>(ScriptList<T>? list, int start, int offset)
    {
        long at = (long)start + offset;
        return list != null && at <= int.MaxValue ? list.Get((int)at) : default;
    }
}
