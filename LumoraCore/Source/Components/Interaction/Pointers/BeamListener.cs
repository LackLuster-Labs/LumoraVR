// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components.Interaction;

// listeners are local to each peers graphs and make trigger colliders hittable without adding synced components - xlinka
public sealed class BeamListener : IInteractionTarget
{
    private static readonly ConditionalWeakTable<World, Dictionary<Slot, BeamListener>> Worlds = new();

    private int _graphs;

    private BeamListener(Slot slot) => Slot = slot;

    public Slot Slot { get; }

    public int InteractionTargetPriority => 0;

    public InteractionDescription GetInteractionDescription(InteractionLaser laser) => new()
    {
        Name = Slot.SlotName.Value,
        Cursor = LaserCursor.Default,
    };

    // world thread. counted, two graphs hearing one slot keep it heard till both stop. the returned undo ends this one
    internal static Action Listen(Slot slot)
    {
        if (slot.World is not { } world)
            return static () => { };
        var heard = Worlds.GetOrCreateValue(world);
        if (!heard.TryGetValue(slot, out var listener))
        {
            listener = new BeamListener(slot);
            heard[slot] = listener;
        }
        listener._graphs++;
        bool ended = false;
        return () =>
        {
            if (ended)
                return;
            ended = true;
            if (--listener._graphs <= 0)
                heard.Remove(slot);
        };
    }

    // null while nothing in the world is heard, the beam checks this before walking anything
    internal static Dictionary<Slot, BeamListener>? In(World? world)
        => world != null && Worlds.TryGetValue(world, out var heard) && heard.Count > 0 ? heard : null;

    // a trigger only counts on the heard slot itself or on a slot under it that holds colliders and nothing else, the
    // way a collider is often stood on a child. a zone or sensor of its own under a heard slot stays bare
    internal static BeamListener? ForTrigger(Dictionary<Slot, BeamListener> heard, Slot slot)
    {
        if (heard.TryGetValue(slot, out var own))
            return own;
        if (slot.Parent is not { } parent || !heard.TryGetValue(parent, out var holder))
            return null;
        foreach (var component in slot.Components)
        {
            if (component is not Collider)
                return null;
        }
        return holder;
    }
}
