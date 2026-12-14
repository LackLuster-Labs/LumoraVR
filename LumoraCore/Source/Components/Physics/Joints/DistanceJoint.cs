// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components;

// with a spring the ends spring back past a limit instead of stopping dead
// connecting puts the connected anchor on the other bodys origin, a characters root, or where Anchor is for the world,
// and MaxDistance at the distance between them then - xlinka
[ComponentCategory("Physics/Joints")]
public class DistanceJoint : PhysicsJoint
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // an old saves spring, newtons per metre and newton seconds per metre. turned into SpringFrequency and
    // SpringDampingRatio the first time the joint runs, then cleared. a write here still lands the same way
    [HideInInspector]
    public readonly Sync<float> Stiffness;

    [HideInInspector]
    public readonly Sync<float> Damping;

    // swings a second past a limit whatever the ends weigh, 0 is a hard stop
    [Quantity(typeof(FrequencyKind), "Hz")]
    public readonly Sync<float> SpringFrequency;

    // 0 swings on, 1 settles with no overshoot
    [Range(0f, 2f, soft: true)]
    public readonly Sync<float> SpringDampingRatio;

    public DistanceJoint()
    {
        MinDistance = new Sync<float>(this, 0f);
        MaxDistance = new Sync<float>(this, 1f);
        Stiffness = new Sync<float>(this, 0f);
        Damping = new Sync<float>(this, 0f);
        SpringFrequency = new Sync<float>(this, 0f);
        SpringDampingRatio = new Sync<float>(this, 0.5f);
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

    // an old spring waits while SpringFrequency is 0 and Stiffness isnt
    public bool OldSpringWaiting => SpringFrequency.Value <= 0f && Stiffness.Value > 0f;

    protected override void ConvertOldSprings()
    {
        if (!OldSpringWaiting)
            return;
        float mass = MovingMass();
        if (!(mass > 0f))
            return;
        float stiffness = Stiffness.Value;
        float frequency = FrequencyOf(stiffness, mass);
        float ratio = RatioOf(stiffness, Damping.Value, mass);
        Stiffness.Value = 0f;
        Damping.Value = 0f;
        SpringFrequency.Value = frequency;
        SpringDampingRatio.Value = ratio;
    }

    // a graph still writing the old fields reopens the spring so it is turned over again with what it wrote. a damping
    // written after the turn takes the strength the frequency has now. a frequency set by hand wins over an old
    // spring still waiting -xlinka
    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (ReferenceEquals(member, SpringFrequency))
        {
            if (WrittenHere(member) && SpringFrequency.Value > 0f && Stiffness.Value > 0f)
            {
                Stiffness.Value = 0f;
                Damping.Value = 0f;
            }
            return;
        }
        bool stiffness = ReferenceEquals(member, Stiffness);
        if ((!stiffness && !ReferenceEquals(member, Damping)) || !WrittenHere(member))
            return;
        if (stiffness && Stiffness.Value > 0f && SpringFrequency.Value > 0f)
            SpringFrequency.Value = 0f;
        else if (!stiffness && Damping.Value > 0f && Stiffness.Value <= 0f && SpringFrequency.Value > 0f && MovingMass() is var mass && mass > 0f)
        {
            Gains(SpringFrequency.Value, 0f, mass, out float strength, out _);
            Stiffness.Value = strength;
            SpringFrequency.Value = 0f;
        }
    }
}
