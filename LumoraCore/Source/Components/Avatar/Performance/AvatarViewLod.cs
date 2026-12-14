// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

public static class AvatarViewLod
{
    public enum Level : byte
    {
        Full,
        Reduced,
        Distant,
        Hidden,
        // drawn as a snapshot of itself (AvatarCrowd), body hidden and only posed for the next snapshot
        StandIn,
    }

    // a camera or mirror films a body within this angle of its forward
    private static readonly float LensCone = MathF.Acos(0.17f);   // 80 degrees
    // closer than this counts as in front whatever way the head faces, it's in view the moment the head turns
    private const float AlwaysNear = 3f;

    // radians from the heads forward to the furthest corner any eye shows, the platform keeps it on the real lens
    // a headset is 63 to 70 deg out to the corner and a wide one well past 80
    public static float ViewHalfAngle { get; set; } = 64f * MathF.PI / 180f;

    // slack past the lens corner, plus a bit more once a body is in so one sat on the edge doesnt flip every frame
    private const float ViewMargin = 10f * MathF.PI / 180f;
    private const float ViewHysteresis = 6f * MathF.PI / 180f;

    // body as a sphere round the hips in the avatars own metres, the feet alone call a body out of view while its
    // head and arms are still on screen
    private const float BodyCentre = 0.9f;
    private const float BodyRadius = 1.1f;

    // true when the spheres nearest edge is inside the cone
    public static bool Sees(float3 eye, float3 forward, float3 centre, float radius, float halfAngle)
    {
        var toward = centre - eye;
        float distance = toward.Length;
        if (distance <= AlwaysNear)
            return true;
        float cos = System.Math.Clamp(float3.Dot(forward, toward / distance), -1f, 1f);
        float off = MathF.Acos(cos) - MathF.Asin(MathF.Min(1f, radius / distance));
        return off <= halfAngle;
    }

    private const float FullWithin = 10f;
    private const float ReducedWithin = 25f;
    private const float HiddenBeyond = 50f;

    private sealed class Entry
    {
        public ulong Frame = ulong.MaxValue;
        public Level Level;
        public float Distance;
        public bool InView;
        public bool Capturing;
        // one per avatar so everything posing one body runs on the same frames, the skeleton gets a whole pose, not
        // IK from one frame and hair from another
        public readonly int Stagger = System.Threading.Interlocked.Increment(ref s_staggers) & 0x7fffffff;
    }

    private static int s_staggers;
    private static readonly ConditionalWeakTable<Slot, Entry> Cache = new();

    // Extra render viewpoints are retained for two frames.
    private sealed class Viewpoints
    {
        public readonly System.Collections.Generic.List<(float3 Eye, float3 Forward, ulong Frame)> Items = new();
    }

    private static readonly ConditionalWeakTable<World, Viewpoints> Seen = new();

    public static void NoteViewpoint(World world, float3 eye, float3 forward)
    {
        if (world == null || forward.LengthSquared < 1e-8f)
            return;
        ulong frame = world.Time?.UpdateIndex ?? 0;
        var list = Seen.GetValue(world, _ => new Viewpoints()).Items;
        lock (list)
        {
            list.RemoveAll(v => frame > v.Frame + 2);
            if (list.Count < 64)
                list.Add((eye, forward.Normalized, frame));
        }
    }

    // a mirror shows what its plane reflects, so the viewer's eye mirrored through it looking at its centre
    public static void NoteMirror(World world, float3 viewerEye, float3 planePoint, float3 planeNormal)
    {
        if (planeNormal.LengthSquared < 1e-8f)
            return;
        var n = planeNormal.Normalized;
        var eye = viewerEye - n * (2f * float3.Dot(viewerEye - planePoint, n));
        NoteViewpoint(world, eye, planePoint - eye);
    }

    public readonly struct View
    {
        public readonly Level Level;
        public readonly float Distance;
        public readonly int Stagger;
        public readonly bool InView;
        public readonly bool Capturing;

        public View(Level level, float distance, int stagger, bool inView, bool capturing)
        {
            Level = level;
            Distance = distance;
            Stagger = stagger;
            InView = inView;
            Capturing = capturing;
        }

        // true on frames the body is posed, IK, hair, animation and skeleton all use it
        public bool PoseFrame(ulong frame)
        {
            if (Capturing)
                return true;
            int every = PoseInterval(Level);
            return every <= 1 || (frame + (ulong)Stagger) % (ulong)every == 0;
        }

        public bool RunsThisFrame(ulong frame)
        {
            if (Capturing)
                return true;
            int every = Interval(Level);
            return every <= 1 || (frame + (ulong)Stagger) % (ulong)every == 0;
        }
    }

    // root = the AvatarForm slot or the user root wearing it, resolve it once and keep it
    public static Level For(Slot? root) => Look(root).Level;

    // distance from the viewers head, 0 when nothing got measured like no viewer, own avatar or easing off
    public static Level For(Slot? root, out float distance)
    {
        var view = Look(root);
        distance = view.Distance;
        return view.Level;
    }

    public static View Look(Slot? root)
    {
        if (root == null || root.IsDestroyed)
            return default;
        var world = root.World;
        var local = world?.LocalUser?.Root;
        if (local == null || local.IsDestroyed || ReferenceEquals(root.ActiveUserRoot, local))
            return default;
        var head = local.HeadSlot;
        if (head == null || head.IsDestroyed)
            return default;

        ulong frame = world!.Time?.UpdateIndex ?? 0;
        var entry = Cache.GetValue(root, _ => new Entry());
        if (entry.Frame != frame)
            Measure(root, world, head, entry, frame);
        return new View(entry.Level, entry.Distance, entry.Stagger, entry.InView, entry.Capturing);
    }

    private static void Measure(Slot root, World world, Slot head, Entry entry, ulong frame)
    {
        var eye = head.GlobalPosition;
        var feet = root.GlobalPosition;
        float distance = (feet - eye).Length;
        float size = MathF.Abs(root.GlobalScale.x);
        if (!(size > 1e-4f) || !float.IsFinite(size))
            size = 1f;
        var centre = feet + root.GlobalRotation * float3.Up * (BodyCentre * size);
        float radius = BodyRadius * size;
        float cone = ViewHalfAngle + ViewMargin + (entry.InView ? ViewHysteresis : 0f);
        bool inView = Sees(eye, head.GlobalRotation * float3.Backward, centre, radius, cone);
        // camera feed on the desktop window, the window shows the cameras view so anything it films counts as in view
        // however the head is turned
        // from the head alone a body in shot behind the wearer gets posed every fourth frame and its hair every
        // fifteenth -xlinka
        if (Lumora.Core.Photos.DesktopFeed.Viewpoint is { IsDestroyed: false } lens && ReferenceEquals(lens.World, world))
        {
            float lensDistance = (feet - lens.GlobalPosition).Length;
            bool lensView = Sees(lens.GlobalPosition, lens.GlobalRotation * float3.Backward, centre, radius, LensCone);
            if ((lensView && !inView) || (lensView == inView && lensDistance < distance))
            {
                distance = lensDistance;
                inView = lensView;
            }
        }

        if (Seen.TryGetValue(world, out var seen))
        {
            lock (seen.Items)
            {
                foreach (var (viewEye, forward, at) in seen.Items)
                {
                    if (frame > at + 2)
                        continue;
                    float far = (feet - viewEye).Length;
                    bool sees = Sees(viewEye, forward, centre, radius, LensCone);
                    if ((sees && !inView) || (sees == inView && far < distance))
                    {
                        distance = far;
                        inView = sees;
                    }
                }
            }
        }

        // a snapshot stays a snapshot with easing on or off, the body under it is hidden either way
        var member = AvatarCrowd.Find(world, root);
        Level level;
        if (member != null && member.Phase == AvatarCrowd.Phase.Picture)
            level = Level.StandIn;
        else if (!EngineSettings.ReduceDistantAvatars)
            level = Level.Full;
        else if (distance >= HiddenBeyond || !inView)
            level = Level.Hidden;
        else if (distance < FullWithin)
            level = Level.Full;
        else if (distance < ReducedWithin)
            level = Level.Reduced;
        else
            level = Level.Distant;

        entry.Frame = frame;
        entry.Level = level;
        entry.Distance = distance;
        entry.InView = inView;
        entry.Capturing = member != null && member.CaptureNow;
    }

    public static int PoseInterval(Level level) => level switch
    {
        Level.Full => 1,
        Level.Reduced => 2,
        Level.Distant => 3,
        Level.Hidden => 4,
        _ => 8,
    };

    // frames between runs for things that only move themselves, Hidden waits longest
    public static int Interval(Level level) => level switch
    {
        Level.Full => 1,
        Level.Reduced => 2,
        Level.Distant => 3,
        _ => 15,
    };

    public static bool RunsThisFrame(Level level, ulong frame, int stagger)
    {
        int every = Interval(level);
        return every <= 1 || (frame + (ulong)(stagger & 0x7fffffff)) % (ulong)every == 0;
    }

    // user root wearing it, else the AvatarForm slot, else null if its not on an avatar
    public static Slot? RootOf(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return null;
        var user = slot.ActiveUserRoot;
        if (user != null && !user.IsDestroyed)
            return user.Slot;
        return slot.GetComponentInParents<AvatarForm>()?.Slot;
    }
}
