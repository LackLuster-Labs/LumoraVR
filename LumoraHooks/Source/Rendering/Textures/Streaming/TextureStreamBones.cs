// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// Cache bone world positions once per frame across all bodies sharing a skeleton. Main thread. - xlinka
internal static class TextureStreamBones
{
    private static readonly Dictionary<ulong, (long Frame, Vector3[] Origins)> Seen = new();

    public static Vector3[] Origins(Skeleton3D skeleton, long frame)
    {
        ulong id = skeleton.GetInstanceId();
        if (Seen.TryGetValue(id, out var known) && known.Frame == frame)
            return known.Origins;
        int count = skeleton.GetBoneCount();
        var origins = known.Origins != null && known.Origins.Length == count ? known.Origins : new Vector3[count];
        var global = skeleton.GlobalTransform;
        for (int b = 0; b < count; b++)
            origins[b] = global * skeleton.GetBoneGlobalPose(b).Origin;
        // skeletons come and go with avatars so a stale table is cheaper to drop whole than to track
        if (Seen.Count >= 512 && !Seen.ContainsKey(id))
            Seen.Clear();
        Seen[id] = (frame, origins);
        return origins;
    }
}
