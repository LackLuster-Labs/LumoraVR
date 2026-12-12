// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// with Stiffness the ends spring back past a limit instead of stopping dead
// connecting puts the connected anchor on the other bodys origin, a characters root, or where Anchor is for the world,
// and MaxDistance at the distance between them then - xlinka
[ComponentCategory("Physics/Joints")]
public class DistanceJoint : PhysicsJoint
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // newtons per metre past a limit, 0 is a hard stop
    public readonly Sync<float> Stiffness;

    // newton seconds per metre along the line
    public readonly Sync<float> Damping;

    public DistanceJoint()
    {
        MinDistance = new Sync<float>(this, 0f);
        MaxDistance = new Sync<float>(this, 1f);
        Stiffness = new Sync<float>(this, 0f);
        Damping = new Sync<float>(this, 0f);
    }

    // the two anchor points in world space
    public void Ends(out float3 here, out float3 there)
    {
        here = Slot.LocalPointToGlobal(Anchor.Value);
        there = OtherSlot is { } other ? other.LocalPointToGlobal(ConnectedAnchor.Value) : ConnectedAnchor.Value;
    }

    public float Length
    {
        get
        {
            Ends(out var here, out var there);
            return float3.Distance(here, there);
        }
    }

    protected override void OnConnected()
    {
        if (OtherSlot != null)
            ConnectedAnchor.Value = float3.Zero;
        Ends(out var here, out var there);
        MaxDistance.Value = float3.Distance(here, there);
    }
}
