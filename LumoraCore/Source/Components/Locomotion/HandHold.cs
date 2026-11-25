// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

internal sealed class HandHold
{
    private float3 _anchor;
    private float3 _velocity;

    public Chirality Side { get; private set; } = Chirality.None;

    public bool Holding => Side != Chirality.None;

    public float3 Anchor => _anchor;

    public float3 Velocity => _velocity;

    public void Begin(Chirality side, in float3 handPoint)
    {
        Side = side;
        _anchor = handPoint;
        _velocity = float3.Zero;
    }

    public void End() => Side = Chirality.None;

    public void Pull(UserRoot root, float delta)
    {
        if (!Holding || HandSlot(root, Side) is not { } hand)
            return;
        var shift = _anchor - hand.GlobalPosition;
        root.Slot.GlobalPosition += shift;
        if (delta > 1e-5f)
        {
            float blend = System.Math.Min(1f, delta * 12f);
            _velocity += (shift / delta - _velocity) * blend;
        }
    }

    public static Slot? HandSlot(UserRoot root, Chirality side) => side switch
    {
        Chirality.Left => root.LeftHandSlot,
        Chirality.Right => root.RightHandSlot,
        _ => null,
    };

    // only what stops people can be climbed, a collider you walk through is not a wall
    public static bool ClimbableWithin(UserRoot root, in float3 point, float radius, List<Slot> scratch)
    {
        var world = root.World;
        if (world == null || radius <= 0f)
            return false;
        scratch.Clear();
        int found = world.Physics.OverlapSphere(point, radius, scratch, hitTriggers: false);
        bool solid = false;
        for (int i = 0; i < found && i < scratch.Count && !solid; i++)
        {
            var slot = scratch[i];
            if (slot == null || slot.IsDestroyed || slot.GetComponentInParents<UserRoot>() != null)
                continue;
            foreach (var collider in slot.GetComponents<Collider>())
            {
                if (!collider.IsDestroyed && collider.Enabled.Value && collider.CharacterCollider.Value
                    && collider.Type.Value is not (ColliderType.Trigger or ColliderType.NoCollision))
                {
                    solid = true;
                    break;
                }
            }
        }
        scratch.Clear();
        return solid;
    }
}
