// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;

namespace Lumora.Core.Components.Avatar;

public enum PoseRefusal
{
    None,
    NoWorld,
    NoAvatar,
    NotHumanoid,
    Seated,
    Calibrating,
}

// local user in the focused world only, changes apply on that worlds thread
public static class PoseMode
{
    private static readonly ConcurrentDictionary<World, bool> Asked = new();

    private static World? Focused
    {
        get
        {
            var world = Engine.Current?.WorldManager?.FocusedWorld;
            return world != null && !world.IsDestroyed && !world.IsUserspace ? world : null;
        }
    }

    public static bool Enabled => IsOn(Focused);

    public static bool IsOn(World? world)
    {
        if (world == null)
            return false;
        return Asked.TryGetValue(world, out bool asked) ? asked : BodyPoser.IsPosing(world);
    }

    public static void SetEnabled(bool on) => SetEnabled(Focused, on);

    public static void SetEnabled(World? world, bool on)
    {
        if (world == null || world.IsDestroyed)
            return;
        Asked[world] = on;
        world.RunSynchronously(() =>
        {
            try
            {
                var root = world.LocalUser?.Root;
                var current = root?.GetRegisteredComponent<BodyPoser>(static p => p.Active.Value);
                if (on && current == null && root != null)
                    BodyPoser.Begin(root);
                else if (!on && current != null)
                    current.End();
            }
            finally
            {
                Asked.TryRemove(world, out _);
            }
        });
    }

    public static bool BallsHidden => BallsHiddenIn(Focused);

    public static bool BallsHiddenIn(World? world) => BodyPoser.In(world)?.BallsHidden == true;

    public static void HideBalls(bool hide) => HideBalls(Focused, hide);

    public static void HideBalls(World? world, bool hide) => BodyPoser.In(world)?.HideBalls(hide);

    // what the last keep or recall did, for the dash to say. number 0 = nothing yet -xlinka
    public static int NotedNumber { get; private set; }
    public static bool NotedKeep { get; private set; }
    public static long NotedAtMs { get; private set; }

    private static void Note(int number, bool keep)
    {
        NotedNumber = number;
        NotedKeep = keep;
        NotedAtMs = Environment.TickCount64;
    }

    // the pose as it is now into a numbered memory, only while posing -xlinka
    public static void Keep(int number) => Keep(Focused, number);

    public static void Keep(World? world, int number)
    {
        if (world == null || world.IsDestroyed || number < 1 || number > PoseMemory.Count)
            return;
        world.RunSynchronously(() =>
        {
            var root = world.LocalUser?.Root;
            var poser = root?.GetRegisteredComponent<BodyPoser>(static p => p.Active.Value && p.IsMine);
            if (poser != null && PoseMemory.Write(number, poser.Capture()))
                Note(number, true);
        });
    }

    // a kept pose back on the body, pose mode turned on for it when off -xlinka
    public static void Recall(int number) => Recall(Focused, number);

    public static void Recall(World? world, int number)
    {
        if (world == null || world.IsDestroyed)
            return;
        var pose = PoseMemory.Read(number);
        if (pose == null)
            return;
        Asked[world] = true;
        world.RunSynchronously(() =>
        {
            try
            {
                var root = world.LocalUser?.Root;
                if (root == null)
                    return;
                var poser = BodyPoser.Begin(root);
                if (poser == null)
                    return;
                poser.Load(pose);
                Note(number, false);
            }
            finally
            {
                Asked.TryRemove(world, out _);
            }
        });
    }

    // read from the dash thread every poll, so looked at twice a second at most. the four legged check walks the whole
    // avatar. a world mid-change reads as fine and the world side checks again -xlinka
    private static World? _lookedAt;
    private static long _lookedAtMs;
    private static PoseRefusal _looked;

    public static PoseRefusal Refusal
    {
        get
        {
            var world = Focused;
            long now = Environment.TickCount64;
            if (!ReferenceEquals(world, _lookedAt) || now - _lookedAtMs > 500)
            {
                _looked = RefusalIn(world);
                _lookedAt = world;
                _lookedAtMs = now;
            }
            return _looked;
        }
    }

    public static PoseRefusal RefusalIn(World? world)
    {
        if (world == null || world.IsDestroyed)
            return PoseRefusal.NoWorld;
        try
        {
            var root = world.LocalUser?.Root;
            return root == null || root.IsDestroyed ? PoseRefusal.NoWorld : RefusalFor(root);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException)
        {
            return PoseRefusal.None;
        }
    }

    internal static PoseRefusal RefusalFor(UserRoot root)
    {
        if (root.World != null && TrackerCalibration.FindActive(root.World) != null)
            return PoseRefusal.Calibrating;
        if (root.Slot.GetComponent<UserInputState>()?.IsMovementSuppressedBy<Seat>() == true
            || root.Slot.Parent?.GetComponent<Seat>() != null)
            return PoseRefusal.Seated;
        var avatar = root.GetRegisteredComponent<AvatarEquipManager>()?.EquippedAvatar;
        if (avatar == null || avatar.IsDestroyed)
            return PoseRefusal.NoAvatar;
        // a four legged body stands on its own solver and its feet arent the humanoid ones this poses -xlinka
        if (QuadrupedIK.ActiveOn(avatar) != null)
            return PoseRefusal.NotHumanoid;
        var ik = WornIK(root);
        if (ik == null || ik.Rig.Target is not { IsDestroyed: false } rig || rig.TryGetBone(Input.BodyNode.Hips) == null
            || rig.TryGetBone(Input.BodyNode.LeftFoot) == null || rig.TryGetBone(Input.BodyNode.RightFoot) == null)
            return PoseRefusal.NotHumanoid;
        return PoseRefusal.None;
    }

    internal static AvatarIK? WornIK(UserRoot root)
        => root.GetRegisteredComponent<AvatarIK>(static ik => ik.IsEquipped && ik.Enabled.Value && ik.IKEnabled.Value);
}
