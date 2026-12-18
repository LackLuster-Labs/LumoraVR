// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components.Avatar;

// every rig in a world, so "is there a rig under this object" walks up from each rig instead of down the whole object.
// a contact volume asked that of the slot under the world root every 120 frames and walked the entire world for it,
// 40 boop receivers on a 60k slot world took 680 ms in one frame - xlinka
internal static class HumanoidRigs
{
    private static readonly ConditionalWeakTable<World, List<HumanoidRig>> ByWorld = new();

    internal static void Add(HumanoidRig rig)
    {
        var world = rig.World;
        if (world == null)
            return;
        var rigs = ByWorld.GetValue(world, static _ => new List<HumanoidRig>());
        lock (rigs)
        {
            if (!rigs.Contains(rig))
                rigs.Add(rig);
        }
    }

    internal static void Remove(HumanoidRig rig)
    {
        var world = rig.World;
        if (world == null || !ByWorld.TryGetValue(world, out var rigs))
            return;
        lock (rigs)
            rigs.Remove(rig);
    }

    // same answer as OwnParts.Component<HumanoidRig>(top) != null: top itself, or below it with no other body on the way
    internal static bool AnyUnder(World? world, Slot? top)
    {
        if (world == null || top == null || !ByWorld.TryGetValue(world, out var rigs))
            return false;
        lock (rigs)
        {
            for (int i = rigs.Count - 1; i >= 0; i--)
            {
                var rig = rigs[i];
                if (rig.IsDestroyed)
                {
                    rigs.RemoveAt(i);
                    continue;
                }
                var slot = rig.Slot;
                if (slot == null || slot.IsDestroyed)
                    continue;
                if (OwnParts.IsUnder(slot, top))
                    return true;
            }
        }
        return false;
    }
}
