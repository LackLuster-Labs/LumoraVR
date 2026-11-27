// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components;

// shared card meshes and beam-constrained objects must use the exact world-frame transform
// disable interpolation and hand latching for the whole registered subtree - xlinka
public static class RenderInPlace
{
    private static readonly Dictionary<Slot, int> Slots = new(ReferenceEqualityComparer.Instance);

    // bumps on every change so a renderer can keep its answer till something changed
    public static int Version { get; private set; }

    public static int Count => Slots.Count;

    public static void Add(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        Slots.TryGetValue(slot, out int held);
        Slots[slot] = held + 1;
        Version++;
    }

    public static void Remove(Slot? slot)
    {
        if (slot == null || !Slots.TryGetValue(slot, out int held))
            return;
        if (held <= 1)
            Slots.Remove(slot);
        else
            Slots[slot] = held - 1;
        Version++;
    }

    // gone for good, whatever held it
    public static void Forget(Slot? slot)
    {
        if (slot != null && Slots.Remove(slot))
            Version++;
    }

    public static bool Contains(Slot slot) => Slots.ContainsKey(slot);

    public static bool Covers(Slot? slot)
    {
        if (Slots.Count == 0)
            return false;
        for (var at = slot; at != null; at = at.Parent)
        {
            if (Slots.ContainsKey(at))
                return true;
        }
        return false;
    }
}
