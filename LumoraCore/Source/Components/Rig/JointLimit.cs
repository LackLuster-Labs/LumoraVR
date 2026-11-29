// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

// Limits are rest-relative. A containing solver applies them during its solve; unclaimed bones update independently.
[DefaultUpdateOrder(RigSchedule.Order)]
public abstract class JointLimit : Component, IRigStep
{
    public readonly Sync<float3> Axis = new(new float3(0f, 0f, 1f));

    // zero means the bones local turn when the limit starts
    public readonly Sync<floatQ> RestRotation = new(new floatQ(0f, 0f, 0f, 0f));

    internal bool Claimed;

    private floatQ _rest = floatQ.Identity;
    private bool _restTaken;

    public override void OnStart()
    {
        base.OnStart();
        TakeRest();
        if (World != null)
            RigSchedule.For(World).Add(this);
    }

    public override void OnUpdate(float delta)
    {
        if (World != null)
            RigSchedule.For(World).Pulse(this, UpdateOrder);
    }

    public override void OnDestroy()
    {
        if (World != null)
            RigSchedule.For(World).Remove(this);
        base.OnDestroy();
    }

    private void TakeRest()
    {
        var stored = RestRotation.Value;
        if (stored.LengthSquared >= 0.5f)
            _rest = stored.Normalized;
        else if (Slot != null)
            _rest = Slot.LocalRotation.Value;
        _restTaken = true;
    }

    public bool RigLive => !Claimed && ShouldRunUpdate;

    public void RigLinks(RigLinks links)
    {
        if (!Claimed)
            links.WriteLocal(Slot);
    }

    public void RigRest() { }

    public void RigStep(float delta) => Apply();

    // the second axis a limit measures turns about the main one against
    protected float3 Secondary => RigMath.Shuffled(Axis.Value);

    public floatQ Limited(floatQ local, out bool changed)
    {
        if (!_restTaken)
            TakeRest();
        var rotation = (_rest.Inverse * local).Normalized;
        var limited = Restrict(rotation).Normalized;
        changed = floatQ.Dot(limited, rotation) is var d && MathF.Abs(d) < 0.9999999f;
        if (!changed)
            return local;
        return (_rest * limited).Normalized;
    }

    public bool Apply()
    {
        if (Slot == null)
            return false;
        var next = Limited(Slot.LocalRotation.Value, out bool changed);
        if (changed)
            Slot.LocalRotation.SetValueSilently(next, change: true);
        return changed;
    }

    protected abstract floatQ Restrict(floatQ rotation);

    protected static floatQ OneAxis(floatQ rotation, float3 axis) => (RigMath.FromTo(rotation * axis, axis) * rotation).Normalized;

    protected static floatQ Twist(floatQ rotation, float3 axis, float3 ortho, float twistLimit)
    {
        twistLimit = System.Math.Clamp(twistLimit, 0f, 180f);
        if (twistLimit >= 180f)
            return rotation;
        var normal = rotation * axis;
        var tangent = RigMath.Square(ref normal, ortho);
        var turned = RigMath.Square(ref normal, rotation * ortho);
        var fixedTwist = (RigMath.FromTo(turned, tangent) * rotation).Normalized;
        if (twistLimit <= 0f)
            return fixedTwist;
        return RigMath.RotateTowards(fixedTwist, rotation, twistLimit);
    }
}
