// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

// stepping into this slot's colliders puts you at the exit, each machine moves only its own user
// whoever lands inside a teleporter steps out of it before it takes them anywhere, so a facing pair never bounces - xlinka
[ComponentCategory("Users/Locomotion")]
public sealed class UserTeleporter : Component
{
    public readonly SyncRef<Slot> Exit;

    // where you stood in this one is where you land in the exit, else on the exit itself
    public readonly Sync<bool> KeepOffset;

    // you turn as far as the exit is turned from this one, about up only
    public readonly Sync<bool> TurnWithExit;

    public readonly Sync<bool> TriggersOnly;

    private bool _wasInside;
    private int _seenSends = -1;

    private sealed class Sends
    {
        public int Count;
    }

    private static readonly ConditionalWeakTable<World, Sends> SendsIn = new();

    public UserTeleporter()
    {
        Exit = new SyncRef<Slot>(this);
        KeepOffset = new Sync<bool>(this, true);
        TurnWithExit = new Sync<bool>(this, true);
        TriggersOnly = new Sync<bool>(this, true);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World is not { } world || world.LocalUser?.Root is not { IsDestroyed: false, Slot: { IsDestroyed: false } } root
            || Slot is not { IsActive: true })
        {
            _wasInside = false;
            return;
        }
        bool inside = Inside(root);
        var sends = SendsIn.GetOrCreateValue(world);
        // after anyone's send every teleporter takes where you are as already in, so the landing one waits for you to leave
        if (_seenSends != sends.Count)
        {
            _seenSends = sends.Count;
            _wasInside = inside;
            return;
        }
        bool entered = inside && !_wasInside;
        _wasInside = inside;
        if (!entered || Exit.Target is not { IsDestroyed: false } exit || ReferenceEquals(exit, Slot))
            return;
        sends.Count++;
        Send(root, exit);
    }

    public override void OnDisabled()
    {
        _wasInside = false;
        base.OnDisabled();
    }

    private void Send(UserRoot root, Slot exit)
    {
        var rootSlot = root.Slot;
        float3 from = rootSlot.GlobalPosition;
        float3 to = KeepOffset.Value ? exit.LocalPointToGlobal(Slot.GlobalPointToLocal(from)) : exit.GlobalPosition;
        if (!(float.IsFinite(to.x) && float.IsFinite(to.y) && float.IsFinite(to.z)))
            return;
        float turn = TurnWithExit.Value ? Yaw(Slot.GlobalRotation * float3.Forward, exit.GlobalRotation * float3.Forward, root.PersonUp) : 0f;
        var body = rootSlot.GetComponent<CharacterController>() ?? root.GetRegisteredComponent<CharacterController>();
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            if (MathF.Abs(turn) > 1e-4f)
                root.TurnAbout(floatQ.AxisAngle(root.PersonUp, turn), from);
            if (body != null)
            {
                var velocity = body.BodyVelocity;
                body.Teleport(to);
                body.SetBodyVelocity(floatQ.AxisAngle(root.PersonUp, turn) * velocity);
            }
            else
            {
                root.SetGlobalPosition(UserRoot.UserNode.Root, to);
            }
        }
        rootSlot.GetComponent<LocomotionController>()?.SyncYawFromRoot();
    }

    private static float Yaw(in float3 from, in float3 to, in float3 up)
    {
        var a = from - up * float3.Dot(from, up);
        var b = to - up * float3.Dot(to, up);
        if (a.LengthSquared < 1e-8f || b.LengthSquared < 1e-8f)
            return 0f;
        a = a.Normalized;
        b = b.Normalized;
        return MathF.Atan2(float3.Dot(float3.Cross(a, b), up), float3.Dot(a, b));
    }

    // from just under the feet to the head so a flat trigger like a disc on the floor counts when you stand in it
    private bool Inside(UserRoot root)
    {
        var feet = root.Slot.GlobalPosition - root.PersonUp * 0.1f;
        var head = root.HeadPosition;
        var components = Slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is not Collider { IsDestroyed: false } collider || !collider.Enabled.Value)
                continue;
            if (TriggersOnly.Value ? collider.Type.Value != ColliderType.Trigger : collider.Type.Value == ColliderType.Passthrough)
                continue;
            var bounds = collider.GetLocalBounds();
            if (Crosses(collider.Slot.GlobalPointToLocal(feet), collider.Slot.GlobalPointToLocal(head), bounds))
                return true;
        }
        return false;
    }

    private static bool Crosses(in float3 a, in float3 b, in BoundingBox box)
    {
        float t0 = 0f, t1 = 1f;
        return Slab(a.x, b.x - a.x, box.Min.x, box.Max.x, ref t0, ref t1)
            && Slab(a.y, b.y - a.y, box.Min.y, box.Max.y, ref t0, ref t1)
            && Slab(a.z, b.z - a.z, box.Min.z, box.Max.z, ref t0, ref t1);
    }

    private static bool Slab(float from, float along, float low, float high, ref float t0, ref float t1)
    {
        if (MathF.Abs(along) < 1e-7f)
            return from >= low && from <= high;
        float near = (low - from) / along, far = (high - from) / along;
        if (near > far)
            (near, far) = (far, near);
        t0 = MathF.Max(t0, near);
        t1 = MathF.Min(t1, far);
        return t0 <= t1;
    }
}
