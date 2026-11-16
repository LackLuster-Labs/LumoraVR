// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

internal static class ScriptUserActions
{
    public const float MaxSpeed = RigidBody.MaxTransferSpeed;

    // doubles so a finite velocity whose square overflows float still clamps to the bound, not zero
    public static float3 Bounded(float3 velocity)
    {
        double length = System.Math.Sqrt((double)velocity.x * velocity.x + (double)velocity.y * velocity.y + (double)velocity.z * velocity.z);
        return length > MaxSpeed ? velocity * (float)(MaxSpeed / length) : velocity;
    }

    // a push can't exceed the bound and never brakes a user already past it
    private static float3 Pushed(float3 now, float3 change)
    {
        var after = now + Bounded(change);
        float limit = MathF.Max(now.Length, MaxSpeed);
        float length = after.Length;
        return length > limit ? after * (limit / length) : after;
    }

    private static IDisposable? AsSelf(World world, User user) => world.DataModelPermissions?.EnterActor(user);

    public static CharacterController? Character(User user)
    {
        var body = ScriptReads.RootOf(user)?.Slot;
        var controller = body is { IsDestroyed: false } ? body.GetComponent<CharacterController>() : null;
        return controller is { IsDestroyed: false, IsReady: true } ? controller : null;
    }

    public static void Push(CharacterController character, float3 change, bool bounded)
        => character.SetBodyVelocity(bounded ? Pushed(character.BodyVelocity, change) : character.BodyVelocity + change);

    public static void SetVelocity(CharacterController character, float3 velocity, bool bounded)
        => character.SetBodyVelocity(bounded ? Bounded(velocity) : velocity);

    public static void SetGravity(World world, User user, CharacterController character, float3 gravity)
    {
        using (AsSelf(world, user))
            character.SetPullThroughWorld(gravity);
    }

    public static bool EquipTool(World world, User user, HandTool hand, ToolItem item)
    {
        using (AsSelf(world, user))
        {
            // take it out of the other hand first so one tool is never in two
            if (item.ActiveTool is HandTool { IsDestroyed: false } other && !ReferenceEquals(other, hand) && ReferenceEquals(other.Slot?.ActiveUser, user))
                other.PutAwayTool(stash: false);
            hand.TakeTool(item);
        }
        return ReferenceEquals(hand.ActiveToolItem.Target, item);
    }

    public static bool PutAwayTool(World world, User user, HandTool hand, bool drop)
    {
        using (AsSelf(world, user))
            hand.PutAwayTool(stash: !drop);
        return hand.ActiveToolItem.Target == null;
    }

    public static void Scale(World world, User user, UserRoot root, float scale, float seconds)
    {
        using (AsSelf(world, user))
            root.ScaleTo(scale, seconds);
    }

    public static void PlaceHips(World world, User user, UserRoot root, float3 position)
    {
        using (AsSelf(world, user))
            root.HipsPosition = position;
    }

    // moves the whole rig with the feet or head, same as placing it by the hips
    public static void Place(World world, User user, UserRoot root, UserRoot.UserNode node, float3 position)
    {
        using (AsSelf(world, user))
            root.SetGlobalPosition(node, position);
    }

    // a rotation this close to all zeros has no usable facing
    internal const float SmallestTurn = 1e-8f;

    // turned about the feet first, so the move then lands them exactly on the point. no rotation keeps the facing
    public static void PlaceFeet(World world, User user, UserRoot root, float3 position, floatQ? rotation)
    {
        using (AsSelf(world, user))
        {
            if (rotation is { } turn)
                root.SetGlobalRotation(UserRoot.UserNode.Feet, turn.Normalized);
            root.SetGlobalPosition(UserRoot.UserNode.Feet, position);
        }
    }

    public static void TurnHips(World world, User user, UserRoot root, floatQ rotation)
    {
        using (AsSelf(world, user))
            root.SetGlobalRotation(UserRoot.UserNode.Hips, rotation.Normalized);
    }

    public static bool Sit(World world, User user, Seat chair)
    {
        using (AsSelf(world, user))
            return chair.TrySit(user);
    }

    // false with nothing done when the local user isn't seated in it
    public static bool Leave(World world, User user, Seat chair)
    {
        if (!chair.IsLocalUserSeated)
            return false;
        using (AsSelf(world, user))
            return chair.Release();
    }

    public static bool Switch(World world, User user, LocomotionController controller, string name, bool exact, out LocomotionModule? match)
    {
        match = null;
        foreach (var module in controller.Modules)
        {
            if (module == null || module.IsDestroyed || string.IsNullOrEmpty(module.DisplayName))
                continue;
            if (exact ? module.DisplayName != name : !module.DisplayName.Contains(name, StringComparison.OrdinalIgnoreCase))
                continue;
            match = module;
            using (AsSelf(world, user))
                controller.ActivateModule(module);
            return ReferenceEquals(controller.ActiveModule, module);
        }
        return false;
    }

    public static int Install(World world, User user, LocomotionController controller, Slot from, bool clear)
    {
        using (AsSelf(world, user))
            return controller.Install(from, clear);
    }

    // one hand, or both for a None side. false when there's no hand
    public static bool LetGo(World world, User user, UserRoot root, Chirality side)
    {
        var grabbers = new List<Grabber>(4);
        var found = new List<Grabber>(2);
        foreach (var hand in side == Chirality.None ? new[] { Chirality.Left, Chirality.Right } : new[] { side })
        {
            ScriptHands.GrabbersOf(ScriptHands.Hand(root, hand), found);
            grabbers.AddRange(found);
        }
        if (grabbers.Count == 0)
            return false;
        using (AsSelf(world, user))
        {
            foreach (var grabber in grabbers)
                grabber.ReleaseAll();
        }
        return true;
    }

    // local input, only while this world is focused
    public static InputInterface? InputHere(World world)
        => world.Focus == World.WorldFocus.Focused ? Engine.Current?.InputInterface : null;

    private static LocomotionController? Locomotion(UserRoot root)
        => root.Slot?.GetComponent<LocomotionController>() is { IsDestroyed: false } controller ? controller : null;

    private static Seat? SeatAt(World world, Slot? slot)
        => slot is { IsDestroyed: false } && ReferenceEquals(slot.World, world) && slot.GetComponent<Seat>() is { IsDestroyed: false } chair
            ? chair
            : null;

    // runs on the targets machine, values rechecked here after the host. false when nothing done
    // velocity skipped while in another world, the body isnt stepping so it would throw the user on return
    public static bool Apply(World world, User user, ScriptUserAsk ask)
    {
        if (ScriptReads.RootOf(user) is not { } root || !root.IsLocalUserRoot)
            return false;
        var vector = ask.Vector.Value;
        switch (ask.Kind.Value)
        {
            case ScriptUserAskKind.Push:
                if (!world.IsFocused || !ScriptPhysics.IsFinite(vector) || Character(user) is not { } pushed)
                    return false;
                Push(pushed, vector, bounded: true);
                return true;
            case ScriptUserAskKind.SetVelocity:
                if (!world.IsFocused || !ScriptPhysics.IsFinite(vector) || Character(user) is not { } set)
                    return false;
                SetVelocity(set, vector, bounded: true);
                return true;
            case ScriptUserAskKind.SetGravity:
                if (!ScriptPhysics.IsFinite(vector) || root.Slot?.GetComponent<CharacterController>() is not { IsDestroyed: false } pulled)
                    return false;
                SetGravity(world, user, pulled, vector);
                return true;
            case ScriptUserAskKind.Scale:
                float scale = ask.Amount.Value, seconds = ask.Seconds.Value;
                if (!float.IsFinite(scale) || !float.IsFinite(seconds))
                    return false;
                Scale(world, user, root, scale, seconds);
                return true;
            case ScriptUserAskKind.PlaceHips:
                if (!ScriptPhysics.IsFinite(vector))
                    return false;
                PlaceHips(world, user, root, vector);
                return true;
            case ScriptUserAskKind.PlaceFeet:
                if (!ScriptPhysics.IsFinite(vector))
                    return false;
                var facing = ask.Rotation.Value;
                float turned = facing.x * facing.x + facing.y * facing.y + facing.z * facing.z + facing.w * facing.w;
                PlaceFeet(world, user, root, vector, ask.Flag.Value && float.IsFinite(turned) && turned >= SmallestTurn ? facing : null);
                return true;
            case ScriptUserAskKind.PlaceHead:
                if (!ScriptPhysics.IsFinite(vector))
                    return false;
                Place(world, user, root, UserRoot.UserNode.Head, vector);
                return true;
            case ScriptUserAskKind.TurnHips:
                var rotation = ask.Rotation.Value;
                float length = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
                if (!float.IsFinite(length) || length < 1e-8f)
                    return false;
                TurnHips(world, user, root, rotation);
                return true;
            case ScriptUserAskKind.SitInSeat:
                return SeatAt(world, ask.Target.Target) is { } chair && Sit(world, user, chair);
            case ScriptUserAskKind.LeaveSeat:
                return SeatAt(world, ask.Target.Target) is { } taken && Leave(world, user, taken);
            case ScriptUserAskKind.SwitchLocomotion:
                return !string.IsNullOrEmpty(ask.Text.Value) && Locomotion(root) is { } switching
                    && Switch(world, user, switching, ask.Text.Value, ask.Flag.Value, out _);
            case ScriptUserAskKind.InstallLocomotions:
                return ask.Target.Target is { IsDestroyed: false } from && ReferenceEquals(from.World, world) && !from.IsLocalElement
                    && Locomotion(root) is { } installing && Install(world, user, installing, from, ask.Flag.Value) > 0;
            case ScriptUserAskKind.LetGo:
                return LetGo(world, user, root, ask.Side.Value);
            case ScriptUserAskKind.HolderHaptic:
                return ask.Target.Target is { IsDestroyed: false } held && ReferenceEquals(held.World, world)
                    && HapticPulse.Buzz(world, root, held, ask.Amount.Value, ask.Seconds.Value) == null;
            default:
                return false;
        }
    }
}
