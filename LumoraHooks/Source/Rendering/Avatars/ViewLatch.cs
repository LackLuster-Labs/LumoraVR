// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Input;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Management;
using Lumora.Godot.Extensions;

namespace Lumora.Godot.Hooks;

// apply the latest tracker delta to tracked-slot renderers before each draw, leaving world data untouched - xlinka
// read base poses on main after the world frame finishes and its thread is idle - xlinka
// skinned hands use ViewLatchHands, world-space panels stay put - xlinka
// use each worlds own tracking frame, released parts return to their nodes current pose - xlinka
public static class ViewLatch
{
    private const int MaxRenderers = 4096;
    // the avatar and its skeletons looked for again every this many finished world frames
    private const int AvatarRescan = 30;
    private static readonly StringName DefaultPose = "default";
    private static readonly StringName HeadTracker = "head";
    private static readonly StringName LeftTracker = "left_hand";
    private static readonly StringName RightTracker = "right_hand";
    internal static StringName LeftHand => LeftTracker;
    internal static StringName RightHand => RightTracker;

    private sealed class Part
    {
        public StringName Tracker = null!;
        // the trackers pose as the world frame took its input, tracking space
        public Transform3D Used;
        // the tracking space this part stands in, at the users size, world space. false = the origin, read live
        public bool Own;
        public Transform3D Frame;
        public readonly List<(MeshInstance3D Mesh, Rid Instance, Transform3D Base)> Drawn = new();
    }

    private static readonly List<Part> Parts = new();
    private static readonly List<Part> Previous = new();
    private static readonly List<Part> Spare = new();
    private static readonly Dictionary<StringName, Transform3D> Taken = new();
    private static readonly Dictionary<StringName, Transform3D> Building = new();
    private static readonly HashSet<Rid> Seen = new();
    private static readonly List<TrackedDeviceDriver> Positioners = new();
    private static readonly Stack<Slot> Walk = new();
    private static Node3D? s_origin;
    private static bool s_on;
    private static bool s_hooked;
    private static readonly Dictionary<Skeleton3D, ViewLatchHands> Hands = new(ReferenceEqualityComparer.Instance);
    private static readonly List<Skeleton3D> Skeletons = new();
    private static readonly List<Skeleton3D> Gone = new();
    private static readonly List<HumanoidRig> Rigs = new();
    private static readonly List<SkinnedMeshRenderer> Skins = new();
    private static readonly HashSet<SkeletonHook> SkeletonHooks = new(ReferenceEqualityComparer.Instance);
    private static readonly List<int> Found = new();
    private static readonly List<(int From, int To)> Copies = new();
    private static int s_avatarIn;
    private static readonly HashSet<StringName> Bodies = new();
    private static readonly List<MeshInstance3D> Drawn = new();

    // the platform names the tracker a body tracker device reads, null for one it doesnt know
    public static System.Func<ITrackedDevice, StringName?>? TrackerOf { get; set; }

    // the runner says when theres a headset drawing, off puts everything back on its world pose
    public static bool On
    {
        get => s_on;
        set
        {
            if (s_on == value)
                return;
            s_on = value;
            if (!value)
                Release();
        }
    }

    public static int Renderers
    {
        get
        {
            int count = 0;
            foreach (var part in Parts)
                count += part.Drawn.Count;
            return count;
        }
    }

    // main, as a world frame takes its input. the drivers read these same poses this frame
    public static void NoteInput()
    {
        Building.Clear();
        if (!s_on)
            return;
        Read(HeadTracker, Building);
        Read(LeftTracker, Building);
        Read(RightTracker, Building);
        foreach (var tracker in Bodies)
            Read(tracker, Building);
    }

    // main, a world frame just finished and its thread is idle. origin = the node the headset tracks under
    public static void Capture(Lumora.Core.Engine? engine, Node3D? origin)
    {
        if (!s_on || engine?.WorldManager is not { } manager)
        {
            Release();
            return;
        }
        s_origin = origin;
        Taken.Clear();
        foreach (var (tracker, pose) in Building)
            Taken[tracker] = pose;

        Previous.Clear();
        Previous.AddRange(Parts);
        Parts.Clear();
        Seen.Clear();
        var worlds = manager.Worlds;
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = worlds[i];
            if (world == null || world.IsDisposed || (world.Focus != World.WorldFocus.Focused && world.Focus != World.WorldFocus.PrivateOverlay))
                continue;
            if (world.LocalUser?.Root is not { IsDestroyed: false } root)
                continue;
            Positioners.Clear();
            root.GetRegisteredComponents(Positioners);
            bool focused = world.Focus == World.WorldFocus.Focused;
            foreach (var positioner in Positioners)
                Gather(positioner, focused);
        }
        // whatever no longer follows a tracker goes back to where its node is now. the base was last frames pose and
        // the node may have moved since, a dropped thing put back there sits a frame off till it moves again -xlinka
        foreach (var part in Previous)
        {
            foreach (var (mesh, instance, basePose) in part.Drawn)
            {
                if (!Seen.Contains(instance) && instance.IsValid)
                    RenderingServer.InstanceSetTransform(instance, NodePose(mesh, basePose));
            }
            part.Drawn.Clear();
            Spare.Add(part);
        }
        Previous.Clear();
        if (--s_avatarIn <= 0)
        {
            s_avatarIn = AvatarRescan;
            FindHands(manager);
        }
        foreach (var (skeleton, hands) in Hands)
        {
            if (GodotObject.IsInstanceValid(skeleton) && GodotObject.IsInstanceValid(hands))
                hands.TakeBase(skeleton);
        }
        if (!s_hooked)
        {
            s_hooked = true;
            RenderingServer.FramePreDraw += Apply;
        }
    }

    private static void Gather(TrackedDeviceDriver positioner, bool focused)
    {
        if (positioner == null || positioner.IsDestroyed || !positioner.IsTracking.Value || positioner.Slot is not { IsDestroyed: false } slot)
            return;
        var device = positioner.TrackedDevice;
        if (device == null)
            return;
        // the focused world draws the headset under the origin. any other world, the overlay, stands its rig where it
        // mirrored it, so its parts move through the frame their own slot shows, never the focused worlds
        bool own = false;
        var frame = Transform3D.Identity;
        if (!focused && SlotHook.TryGetDrawnTransform(slot, out var drawnSlot)
            && ViewFrameMath.TryOwnFrame(drawnSlot, ViewFrameMath.Rigid(device.RawRotation.ToGodot(), device.RawPosition.ToGodot()), out frame))
            own = true;
        StringName? tracker = device.CorrespondingBodyNode switch
        {
            BodyNode.Head => HeadTracker,
            BodyNode.LeftController or BodyNode.LeftHand => LeftTracker,
            BodyNode.RightController or BodyNode.RightHand => RightTracker,
            _ => null,
        };
        // hips, feet and every other puck by the tracker the driver reads it from, taken from the next frame on
        if (tracker == null && TrackerOf?.Invoke(device) is { } body)
        {
            tracker = body;
            Bodies.Add(body);
        }
        if (tracker == null || !Taken.TryGetValue(tracker, out var used))
            return;
        var part = Spare.Count > 0 ? Spare[^1] : new Part();
        if (Spare.Count > 0)
            Spare.RemoveAt(Spare.Count - 1);
        part.Tracker = tracker;
        part.Used = used;
        part.Own = own;
        part.Frame = frame;
        part.Drawn.Clear();
        Walk.Clear();
        Walk.Push(slot);
        int renderers = 0;
        // a held Loom card is drawn with its plate and wires in shared meshes, latching its canvas alone slid it off
        // them. it and anything else in place lands whole with the frame, see RenderInPlace -xlinka
        bool anyInPlace = RenderInPlace.Count > 0;
        if (anyInPlace && RenderInPlace.Covers(slot))
            Walk.Clear();
        while (Walk.Count > 0 && renderers < MaxRenderers)
        {
            var at = Walk.Pop();
            if (at.IsDestroyed || (anyInPlace && RenderInPlace.Contains(at)))
                continue;
            foreach (var component in at.Components)
            {
                if (component is not IImplementable { Hook: IDrawnInstances drawn })
                    continue;
                Drawn.Clear();
                drawn.CollectDrawn(Drawn);
                foreach (var mesh in Drawn)
                {
                    if (mesh.Skin != null || !mesh.IsInsideTree())
                        continue;
                    var instance = mesh.GetInstance();
                    // a part under another tracked part moves with the nearer one only
                    if (!instance.IsValid || !Seen.Add(instance))
                        continue;
                    part.Drawn.Add((mesh, instance, mesh.GlobalTransform));
                    renderers++;
                }
            }
            foreach (var child in at.Children)
                Walk.Push(child);
            foreach (var child in at.LocalChildren)
                Walk.Push(child);
        }
        if (part.Drawn.Count > 0)
            Parts.Add(part);
        else
            Spare.Add(part);
    }

    // the local avatars hand bones on every skeleton that draws them, the eye view twins too
    private static void FindHands(WorldManager manager)
    {
        Skeletons.Clear();
        var worlds = manager.Worlds;
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = worlds[i];
            if (world == null || world.IsDisposed || world.Focus != World.WorldFocus.Focused
                || world.LocalUser?.Root is not { IsDestroyed: false } root || root.Slot is not { IsDestroyed: false } user)
                continue;
            Rigs.Clear();
            user.GetComponentsInChildren(Rigs);
            foreach (var rig in Rigs)
            {
                if (rig.IsDestroyed || rig.Slot is not { IsDestroyed: false } avatar)
                    continue;
                var left = rig.TryGetBone(BodyNode.LeftHand);
                var right = rig.TryGetBone(BodyNode.RightHand);
                var leftUpper = rig.TryGetBone(BodyNode.LeftUpperArm);
                var leftLower = rig.TryGetBone(BodyNode.LeftLowerArm);
                var rightUpper = rig.TryGetBone(BodyNode.RightUpperArm);
                var rightLower = rig.TryGetBone(BodyNode.RightLowerArm);
                if (left == null && right == null)
                    continue;
                Skins.Clear();
                SkeletonHooks.Clear();
                avatar.GetComponentsInChildren(Skins);
                foreach (var skin in Skins)
                {
                    if (skin.Skeleton.Target?.Hook is not SkeletonHook hook || !SkeletonHooks.Add(hook))
                        continue;
                    int l = left != null ? hook.GetBoneIndex(left) : -1;
                    int r = right != null ? hook.GetBoneIndex(right) : -1;
                    if (l < 0 && r < 0)
                        continue;
                    var arms = new ViewLatchHands.Arms(
                        leftUpper != null ? hook.GetBoneIndex(leftUpper) : -1, leftLower != null ? hook.GetBoneIndex(leftLower) : -1, l,
                        rightUpper != null ? hook.GetBoneIndex(rightUpper) : -1, rightLower != null ? hook.GetBoneIndex(rightLower) : -1, r);
                    Copies.Clear();
                    AddCopies(hook, leftUpper, arms.LeftUpper);
                    AddCopies(hook, leftLower, arms.LeftLower);
                    AddCopies(hook, left, l);
                    AddCopies(hook, rightUpper, arms.RightUpper);
                    AddCopies(hook, rightLower, arms.RightLower);
                    AddCopies(hook, right, r);
                    int first = Skeletons.Count;
                    hook.CollectDrawnSkeletons(Skeletons);
                    for (int k = first; k < Skeletons.Count; k++)
                        Want(Skeletons[k], arms);
                }
            }
        }
        // a skeleton no longer the local avatars loses its modifier
        Gone.Clear();
        foreach (var skeleton in Hands.Keys)
        {
            if (!Skeletons.Contains(skeleton))
                Gone.Add(skeleton);
        }
        foreach (var skeleton in Gone)
            Drop(skeleton);
    }

    private static void Want(Skeleton3D skeleton, in ViewLatchHands.Arms arms)
    {
        if (!Hands.TryGetValue(skeleton, out var hands) || !GodotObject.IsInstanceValid(hands))
        {
            hands = new ViewLatchHands { Name = "ViewLatchHands" };
            skeleton.AddChild(hands);
            Hands[skeleton] = hands;
        }
        // last among the skeletons modifiers, after the glide
        skeleton.MoveChild(hands, -1);
        hands.Bind(arms, Copies);
    }

    // a slot the builder lists twice has a second bone, it takes the pose the latch gives the first - xlinka
    private static void AddCopies(SkeletonHook hook, Slot? slot, int primary)
    {
        if (slot == null || primary < 0)
            return;
        Found.Clear();
        hook.CollectBoneIndices(slot, Found);
        foreach (int index in Found)
        {
            if (index != primary)
                Copies.Add((primary, index));
        }
    }

    private static void Drop(Skeleton3D skeleton)
    {
        if (Hands.Remove(skeleton, out var hands) && GodotObject.IsInstanceValid(hands))
            hands.QueueFree();
    }

    // the move a tracker made since the poses the world frame was built from, in world space through the origin and
    // the world scale the runtime draws the head with
    internal static bool TryWorldMove(StringName tracker, out Transform3D move)
    {
        move = Transform3D.Identity;
        if (!s_on || !TryOriginFrame(out var frame) || !Taken.TryGetValue(tracker, out var used) || !TryRead(tracker, out var latest))
            return false;
        move = ViewFrameMath.Move(frame, used, latest);
        return true;
    }

    private static bool TryOriginFrame(out Transform3D frame)
    {
        frame = Transform3D.Identity;
        var origin = s_origin;
        if (origin == null || !GodotObject.IsInstanceValid(origin) || !origin.IsInsideTree())
            return false;
        frame = ViewFrameMath.Scaled(origin.GlobalTransform, (float)XRServer.WorldScale);
        return true;
    }

    private static Transform3D NodePose(MeshInstance3D mesh, in Transform3D fallback)
        => GodotObject.IsInstanceValid(mesh) && mesh.IsInsideTree() ? mesh.GlobalTransform : fallback;

    // pre-draw every view frame. the glide of everything the world moved first, your own parts over it
    private static void Apply()
    {
        ViewBlend.Apply(Seen);
        if (!s_on || Parts.Count == 0)
            return;
        using var godotSideCost = GodotSideCost.Time("ViewLatch");
        bool haveOrigin = TryOriginFrame(out var originFrame);
        foreach (var part in Parts)
        {
            if (!part.Own && !haveOrigin)
                continue;
            if (!TryRead(part.Tracker, out var latest))
                continue;
            var delta = ViewFrameMath.Move(part.Own ? part.Frame : originFrame, part.Used, latest);
            foreach (var (_, instance, basePose) in part.Drawn)
            {
                if (instance.IsValid)
                    RenderingServer.InstanceSetTransform(instance, delta * basePose);
            }
        }
    }

    private static void Release()
    {
        foreach (var part in Parts)
        {
            foreach (var (mesh, instance, basePose) in part.Drawn)
            {
                if (instance.IsValid)
                    RenderingServer.InstanceSetTransform(instance, NodePose(mesh, basePose));
            }
            part.Drawn.Clear();
            Spare.Add(part);
        }
        Parts.Clear();
        Seen.Clear();
        Taken.Clear();
        Gone.Clear();
        Gone.AddRange(Hands.Keys);
        foreach (var skeleton in Gone)
            Drop(skeleton);
        s_avatarIn = 0;
    }

    private static void Read(StringName tracker, Dictionary<StringName, Transform3D> into)
    {
        if (TryRead(tracker, out var pose))
            into[tracker] = pose;
    }

    private static bool TryRead(StringName tracker, out Transform3D pose)
    {
        pose = Transform3D.Identity;
        if (XRServer.GetTracker(tracker) is not XRPositionalTracker positional)
            return false;
        var xrPose = positional.GetPose(DefaultPose);
        if (xrPose == null || !xrPose.HasTrackingData || xrPose.TrackingConfidence == XRPose.TrackingConfidenceEnum.None)
            return false;
        pose = xrPose.Transform;
        return true;
    }
}
