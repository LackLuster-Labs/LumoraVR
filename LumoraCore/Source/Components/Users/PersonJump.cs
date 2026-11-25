// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

public enum JumpBar
{
    None,
    Self,
    Blocked,
    TheirBody,
    OwnBody,
    Seat,
    Held,
    NoGround,
    NoLanding,
    Role,
}

public static class JumpLocale
{
    public static readonly LocaleText Jump = "Jump.Label".AsLocale("Jump to");
    public static readonly LocaleText Refused = "Jump.Refused".AsLocale("Can't land");
    public static readonly LocaleText TheirBody = "Jump.Bar.TheirBody".AsLocale("They have no body here yet");
    public static readonly LocaleText OwnBody = "Jump.Bar.OwnBody".AsLocale("You have no body here yet");
    public static readonly LocaleText Seat = "Jump.Bar.Seat".AsLocale("Your seat won't let you go");
    public static readonly LocaleText Held = "Jump.Bar.Held".AsLocale("Your movement is locked right now");
    public static readonly LocaleText NoGround = "Jump.Bar.NoGround".AsLocale("Nothing to stand on near them");
    public static readonly LocaleText NoLanding = "Jump.Bar.NoLanding".AsLocale("This world won't let you land near them");
    public static readonly LocaleText Role = "Jump.Bar.Role".AsLocale("Your role here doesn't let you jump to people");

    public static LocaleText Why(JumpBar bar) => bar switch
    {
        JumpBar.Role => Role,
        JumpBar.TheirBody => TheirBody,
        JumpBar.OwnBody => OwnBody,
        JumpBar.Seat => Seat,
        JumpBar.Held => Held,
        JumpBar.NoGround => NoGround,
        JumpBar.NoLanding => NoLanding,
        _ => LocaleText.Empty,
    };
}

// Only the jumper machine moves its own body: land by the target shoulder on standable ground using jumper gravity, face the target, and preserve jumper scale.
public static class PersonJump
{
    // metres at size one, room round the one arrived at plus room round the one arriving. near ring is for a ledge or
    // a beam where the far one has nothing under it
    private const float TheirRoom = 0.8f;
    private const float OwnRoom = 0.6f;
    private const float TheirRoomNear = 0.3f;
    private const float OwnRoomNear = 0.35f;
    private const float OwnRadius = 0.3f;
    private const float LowestHead = 0.4f;
    private const float ChestShare = 0.6f;
    private const float ShallowDrop = 2f;
    private const float DeepDrop = 200f;
    private const float SmallObject = 0.6f;
    private const int SkipLimit = 6;

    // shoulder first so nobody lands in someones face or between them and a mirror, straight in front dead last
    private static readonly float[] Bearings = { -45f, 45f, -90f, 90f, -135f, 135f, 180f, 0f };

    private enum Footing { None, Firm, Refused }

    public static bool Offered(User? target) => target is { IsDestroyed: false, IsLocal: false } && !target.IsBlockedByMe;

    public static UserRoot? RootOf(User? user)
    {
        if (user == null || user.IsDestroyed)
            return null;
        var root = user.Root;
        if (root is not { IsDestroyed: false })
            root = user.UserRootRef.Target;
        return root is { IsDestroyed: false, Slot: { IsDestroyed: false } } ? root : null;
    }

    // cheap enough for a row that redraws every quarter second, no casts
    public static JumpBar Check(User? target)
    {
        if (target == null || target.IsDestroyed)
            return JumpBar.TheirBody;
        if (target.IsLocal)
            return JumpBar.Self;
        if (target.IsBlockedByMe)
            return JumpBar.Blocked;
        var world = target.World;
        if (world == null || world.IsDestroyed || world.IsUserspace)
            return JumpBar.TheirBody;
        if (world.DataModelPermissions?.AllowsFeature(world.LocalUser, DataModelPermissionFeature.JumpToUser) == false)
            return JumpBar.Role;
        var own = RootOf(world.LocalUser);
        if (own == null || own.HeadSlot is not { IsDestroyed: false })
            return JumpBar.OwnBody;
        var theirs = RootOf(target);
        if (theirs == null || theirs.HeadSlot is not { IsDestroyed: false } head || !UserRoot.CanStand(head.GlobalPosition, floatQ.Identity))
            return JumpBar.TheirBody;
        return Holds(own);
    }

    // the whole search without moving anyone, for a menu that wants to grey out before the press
    public static JumpBar Look(User? target)
    {
        var bar = Check(target);
        if (bar != JumpBar.None)
            return bar;
        var own = RootOf(target!.World.LocalUser)!;
        return Land(target.World, own, RootOf(target)!, out _, out bar) ? JumpBar.None : bar;
    }

    // world thread of the targets world
    public static JumpBar Go(User? target)
    {
        var bar = Check(target);
        if (bar != JumpBar.None)
            return bar;
        var world = target!.World;
        var own = RootOf(world.LocalUser)!;
        var theirs = RootOf(target)!;
        if (!Land(world, own, theirs, out var feet, out bar))
            return bar;

        // only out of the chair once there's somewhere to go, then again from where standing up left the body and
        // at the size it stands at, a seat sizes its sitter
        bool stood = StandUp(own);
        if (own.Slot.GetComponent<UserInputState>()?.IsMovementSuppressedBy<Avatar.Seat>() == true)
            return JumpBar.Seat;
        if (stood && !Land(world, own, theirs, out feet, out bar))
            return bar;
        Move(own, theirs, feet);
        return JumpBar.None;
    }

    // a seat that lets go on a jump lets go for this too, one that doesnt is a ride and keeps its rider. anything else
    // holding the walk, body calibration or an avatars own hold, holds this as well
    private static JumpBar Holds(UserRoot own)
    {
        var input = own.Slot.GetComponent<UserInputState>();
        if (input == null || !input.MovementSuppressed)
            return JumpBar.None;
        var holders = new List<object>(2);
        input.CopyMovementHolders(holders);
        var bar = JumpBar.None;
        foreach (var holder in holders)
        {
            if (holder is Component { IsDestroyed: true })
                continue;
            if (holder is not Avatar.Seat seat)
                return JumpBar.Held;
            if (!seat.ReleaseOnJump.Value)
                bar = JumpBar.Seat;
        }
        return bar;
    }

    private static bool StandUp(UserRoot own)
    {
        var input = own.Slot.GetComponent<UserInputState>();
        if (input == null || !input.MovementSuppressed)
            return false;
        var holders = new List<object>(2);
        input.CopyMovementHolders(holders);
        bool stood = false;
        foreach (var holder in holders)
        {
            if (holder is Avatar.Seat { IsDestroyed: false } seat && seat.ReleaseOnJump.Value)
                stood |= seat.Release();
        }
        return stood;
    }

    private static void Move(UserRoot own, UserRoot theirs, in float3 feet)
    {
        var body = BodyOf(own);
        float3 up = own.PersonUp;
        using var engine = own.World?.DataModelPermissions?.EnterSystemBypass();

        // turn about the head before working out where the root goes, the head sits off the root in a room
        var toThem = Flat(theirs.HeadPosition - feet, up);
        if (toThem.LengthSquared > 1e-8f)
        {
            float turn = Turn(own.HeadFacingDirection, toThem.Normalized, up);
            if (MathF.Abs(turn) > 1e-4f)
                own.RotateYawAroundHead(turn);
        }

        var root = feet - Flat(own.HeadPosition - own.Slot.GlobalPosition, up);
        if (body != null)
        {
            body.Teleport(root);
            body.SetBodyVelocity(float3.Zero);
        }
        else
        {
            own.SetGlobalPosition(UserRoot.UserNode.Root, root);
        }
        own.Slot.GetComponent<LocomotionController>()?.SyncYawFromRoot();
    }

    // THE LANDING
    // their floor is under their head at their roots height along the jumpers up, so a seated target gives the seat
    // and a flier gives a point in the air, and the casts find the real ground from there -xlinka
    private static bool Land(World world, UserRoot own, UserRoot theirs, out float3 feet, out JumpBar bar)
    {
        feet = default;
        bar = JumpBar.NoGround;
        var body = BodyOf(own);
        var walk = own.Slot.GetComponent<LocomotionController>();
        float3 up = own.PersonUp;
        float ownSize = Size(own);
        float theirSize = Size(theirs);
        float size = MathF.Max(ownSize, theirSize);
        float3 head = theirs.HeadPosition;
        float theirHeight = MathF.Max(float3.Dot(head - theirs.Slot.GlobalPosition, up), LowestHead * theirSize);
        float ownHeight = MathF.Max(float3.Dot(own.HeadPosition - own.Slot.GlobalPosition, up), LowestHead * ownSize);
        float3 floor = head - up * theirHeight;
        float3 ahead = Ahead(theirs, own, head, up);
        float far = TheirRoom * theirSize + OwnRoom * ownSize;
        float near = TheirRoomNear * theirSize + OwnRoomNear * ownSize;
        bool hovers = body != null && (body.Flying || body.Weightless) || walk?.ActiveModule is NoclipLocomotion { IsDestroyed: false };
        var people = new List<User>();

        if (world.Hook is not IPhysicsQueryHook)
        {
            // nothing to cast against, their own floor is the best there is
            float3 lift = hovers ? up * (theirHeight - ownHeight) : float3.Zero;
            foreach (float ring in new[] { far, near })
            {
                foreach (float bearing in Bearings)
                {
                    var spot = floor + lift + Bearing(ahead, up, bearing) * ring;
                    if (UserRoot.CanStand(spot, floatQ.Identity) && !Taken(world, own, theirs, spot, up, ownHeight, ownSize, people))
                    {
                        feet = spot;
                        return true;
                    }
                }
            }
            return false;
        }

        var physics = world.Physics;
        var skip = new List<Slot>(2) { own.Slot, theirs.Slot };
        float slope = body?.MaximumTractionSlope.Value ?? 45f;
        float3 chest = up * (theirHeight * ChestShare);
        float3 from = floor + chest;
        bool refused = false;
        float3? cramped = null;

        foreach (float ring in new[] { far, near })
        {
            foreach (float bearing in Bearings)
            {
                var spot = floor + Bearing(ahead, up, bearing) * ring;
                if (!UserRoot.CanStand(spot, floatQ.Identity) || Walled(physics, from, spot + chest, skip))
                    continue;
                var footing = Ground(physics, spot + chest, -up, theirHeight * ChestShare + ShallowDrop * size, skip, up, slope, ownSize, out var at);
                if (footing == Footing.Refused)
                    refused = true;
                if (footing != Footing.Firm || !UserRoot.CanStand(at, floatQ.Identity))
                    continue;
                if (Headroom(physics, at, up, ownHeight, ownSize, skip) && !Taken(world, own, theirs, at, up, ownHeight, ownSize, people))
                {
                    feet = at;
                    return true;
                }
                cramped ??= at;
            }
        }

        // a giant indoors or a crowd round them, the floor next to them still beats not going at all
        if (cramped is { } squeezed)
        {
            feet = squeezed;
            return true;
        }

        // a flier going to a flier hangs next to them heads level, nothing under either of them needed
        if (hovers)
        {
            foreach (float bearing in Bearings)
            {
                var spot = head - up * ownHeight + Bearing(ahead, up, bearing) * far;
                if (UserRoot.CanStand(spot, floatQ.Identity) && !Walled(physics, head, spot + up * ownHeight, skip)
                    && !Taken(world, own, theirs, spot, up, ownHeight, ownSize, people))
                {
                    feet = spot;
                    return true;
                }
            }
        }

        // up in the air and the jumper walks, so the ground under them however far down it is
        foreach (float bearing in Bearings)
        {
            var spot = floor + Bearing(ahead, up, bearing) * far;
            if (!UserRoot.CanStand(spot, floatQ.Identity) || Walled(physics, from, spot + chest, skip))
                continue;
            var footing = Ground(physics, spot + chest, -up, theirHeight * ChestShare + DeepDrop * size, skip, up, slope, ownSize, out var at);
            if (footing == Footing.Refused)
                refused = true;
            if (footing == Footing.Firm && UserRoot.CanStand(at, floatQ.Identity))
            {
                feet = at;
                return true;
            }
        }

        bar = refused ? JumpBar.NoLanding : JumpBar.NoGround;
        return false;
    }

    private static CharacterController? BodyOf(UserRoot root)
        => root.Slot.GetComponent<CharacterController>() ?? root.GetRegisteredComponent<CharacterController>();

    private static float Size(UserRoot root)
    {
        float size = MathF.Abs(root.GlobalScale);
        return float.IsFinite(size) && size > 1e-4f ? size : 1f;
    }

    private static float3 Flat(in float3 v, in float3 up) => v - up * float3.Dot(v, up);

    // their facing, else from them towards the jumper, else anything level
    private static float3 Ahead(UserRoot theirs, UserRoot own, in float3 head, in float3 up)
    {
        var facing = Flat(theirs.HeadFacingDirection, up);
        if (facing.LengthSquared < 1e-6f)
            facing = Flat(own.HeadPosition - head, up);
        if (facing.LengthSquared < 1e-6f)
            facing = Flat(float3.Backward, up);
        if (facing.LengthSquared < 1e-6f)
            facing = Flat(float3.Right, up);
        return facing.Normalized;
    }

    private static float3 Bearing(in float3 ahead, in float3 up, float degrees)
        => floatQ.AxisAngle(up, degrees * (MathF.PI / 180f)) * ahead;

    // signed yaw about up taking one level direction onto another
    private static float Turn(in float3 from, in float3 to, in float3 up)
    {
        var a = Flat(from, up);
        if (a.LengthSquared < 1e-8f)
            return 0f;
        a = a.Normalized;
        return MathF.Atan2(float3.Dot(float3.Cross(a, to), up), float3.Dot(a, to));
    }

    // somebody already stood there, the second friend to jump in lands on the next bearing not inside the first
    private static bool Taken(World world, UserRoot own, UserRoot theirs, in float3 at, in float3 up, float ownHeight, float ownSize, List<User> people)
    {
        world.Physics.OverlapPeople(at + up * (ownHeight * 0.5f), OwnRadius * ownSize, people);
        foreach (var user in people)
        {
            if (!ReferenceEquals(user, own.ActiveUser) && !ReferenceEquals(user, theirs.ActiveUser))
            {
                people.Clear();
                return true;
            }
        }
        people.Clear();
        return false;
    }

    private static bool Walled(WorldPhysics physics, in float3 from, in float3 to, List<Slot> skip)
    {
        var span = to - from;
        float length = span.Length;
        if (length < 1e-4f)
            return false;
        return Solid(physics, from, span / length, length, skip);
    }

    private static bool Headroom(WorldPhysics physics, in float3 at, in float3 up, float ownHeight, float ownSize, List<Slot> skip)
        => !Solid(physics, at + up * (0.05f * ownSize), up, ownHeight, skip);

    // people and anything that doesnt collide get walked through, the platform ray only gives the first hit
    private static bool Solid(WorldPhysics physics, float3 from, in float3 direction, float length, List<Slot> skip)
    {
        for (int i = 0; i < SkipLimit && length > 1e-4f; i++)
        {
            if (!physics.Raycast(in from, in direction, length, skip, out var hit))
                return false;
            if (!PassesThrough(hit.Slot))
                return true;
            float advance = MathF.Max(hit.Distance, 0f) + 0.001f;
            from += direction * advance;
            length -= advance;
        }
        return false;
    }

    private static bool PassesThrough(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed || slot.ActiveUserRoot != null)
            return true;
        var collider = slot.GetComponent<Collider>();
        return collider != null && (collider.IgnoreRaycasts.Value || collider.Type.Value is ColliderType.NoCollision or ColliderType.CharacterController);
    }

    // tagged landing beats every other rule, a LandingBlock refuses the spot, sensors and small loose things are
    // fallen through, the rest is ground if the jumper could walk on it
    private static Footing Ground(WorldPhysics physics, float3 from, in float3 down, float length, List<Slot> skip,
        in float3 up, float slope, float ownSize, out float3 at)
    {
        at = default;
        for (int i = 0; i < SkipLimit && length > 1e-4f; i++)
        {
            if (!physics.Raycast(in from, in down, length, skip, out var hit, hitTriggers: true))
                return Footing.None;
            var slot = hit.Slot;
            if (!PassesThrough(slot))
            {
                if (slot!.GetComponentInParents<LandingSurface>() is { Enabled.Value: true })
                {
                    at = hit.Point;
                    return Footing.Firm;
                }
                if (slot.GetComponentInParents<LandingBlock>() is { Enabled.Value: true })
                    return Footing.Refused;
                bool sensor = slot.GetComponent<Collider>() is { Type.Value: ColliderType.Trigger };
                if (!sensor && !Small(slot, ownSize))
                {
                    var normal = hit.Normal;
                    if (normal.LengthSquared < 1e-6f)
                        return Footing.None;
                    float tilt = MathF.Acos(System.Math.Clamp(float3.Dot(normal.Normalized, up), -1f, 1f)) * (180f / MathF.PI);
                    if (tilt > slope)
                        return Footing.None;
                    at = hit.Point;
                    return Footing.Firm;
                }
            }
            float advance = MathF.Max(hit.Distance, 0f) + 0.001f;
            from += down * advance;
            length -= advance;
        }
        return Footing.None;
    }

    // whole object not the one collider, a chair's pad is small and the chair isnt
    private static bool Small(Slot slot, float ownSize)
    {
        var root = slot.ObjectRoot;
        if (root == null || root.IsDestroyed || ReferenceEquals(root, slot.World?.RootSlot))
            root = slot;
        if (!SlotBoundsHelper.TryComputeWorldBounds(root, out var bounds))
            return false;
        var extent = bounds.Size;
        return MathF.Max(extent.x, MathF.Max(extent.y, extent.z)) < SmallObject * ownSize;
    }
}
