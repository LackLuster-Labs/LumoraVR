// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace Lumora.Godot.Hooks;

// world driven renderers and bones interpolate over one world frame, nodes keep world poses and teleports land
// at once. pending moves all start together when the world frame lands, running ones carry on till then and every
// bone and renderer shares one view clock
// carried objects hold their drawn pose and land with the origin, tracked parts use ViewLatch instead
// interpolation starts one view frame back so a world frame done inside one view frame lands straight away.
// desktop pre-draw interpolates too while the world can park off main - xlinka
public static class ViewBlend
{
    // a move this far in one world frame is a jump, not motion
    private const float JumpMetres = 4f;
    private const double IntervalSmoothing = 0.2;
    private const double MaxIntervalMs = 200.0;

    // the owner field is the id of the node the instance belongs to. a freed instance keeps its non zero id, so the node being
    // there is what says the instance still is - xlinka
    private struct Glide
    {
        public Transform3D From;
        public Transform3D To;
        public long Started;
        public ulong Owner;
    }

    private struct Held
    {
        public Transform3D Drawn;
        public Transform3D To;
        public ulong Owner;
    }

    // moved in the open world frame, From = where it is drawn when no glide runs
    private struct Next
    {
        public Transform3D From;
        public Transform3D To;
        public ulong Owner;
    }

    private static bool Alive(Rid instance, ulong owner) => instance.IsValid && GodotObject.IsInstanceIdValid(owner);

    private static readonly Dictionary<Rid, Glide> Gliding = new();
    // what rides with you, moved in the open world frame and waiting for it to land
    private static readonly Dictionary<Rid, Held> Holding = new();
    // what everyone else moved, waiting for the frame to land to start its glide
    private static readonly Dictionary<Rid, Next> Pending = new();
    private static readonly List<SkeletonHook> Wanted = new();
    private static readonly HashSet<SkeletonHook> Skeletons = new(ReferenceEqualityComparer.Instance);
    private static readonly List<SkeletonHook> Quiet = new();
    private static readonly List<Rid> Done = new();
    private static bool s_on;
    private static long s_landed;
    private static double s_intervalMs = -1.0;
    private static ulong s_nowFrame = ulong.MaxValue;
    private static long s_now;
    // one view frame, smoothed, -1 = none yet
    private static double s_viewMs = -1.0;
    private static bool s_drawHooked;
    private static ulong s_appliedFrame = ulong.MaxValue;

    // main thread, a headset draws with the view first
    public static bool On
    {
        get => s_on;
        set
        {
            if (s_on == value)
                return;
            s_on = value;
            if (!value)
                Finish();
            else if (!s_drawHooked)
            {
                // the latch places your parts after this when its on, the same frame runs it once
                s_drawHooked = true;
                RenderingServer.FramePreDraw += () => Apply(null);
            }
        }
    }

    // how long one world frame takes to land after the last, smoothed. the glide length
    public static double IntervalMs => s_intervalMs;

    public static int Active => Gliding.Count + Pending.Count;

    // the view frames clock, read once a frame. the skeletons glide in their update and the renderers at the draw, both
    // at this
    internal static long Now()
    {
        ulong frame = global::Godot.Engine.GetProcessFrames();
        if (frame != s_nowFrame)
        {
            long at = Stopwatch.GetTimestamp();
            if (frame == s_nowFrame + 1 && s_now != 0)
            {
                double ms = (at - s_now) * 1000.0 / Stopwatch.Frequency;
                if (ms > 0.0 && ms < MaxIntervalMs)
                    s_viewMs = s_viewMs < 0.0 ? ms : s_viewMs + (ms - s_viewMs) * IntervalSmoothing;
            }
            s_nowFrame = frame;
            s_now = at;
        }
        return s_now;
    }

    // where a glide that starts on this view frame begins, a view frame back so it shows its first step now
    private static long GlideStart(long now)
        => s_viewMs > 0.0 ? now - (long)(s_viewMs * Stopwatch.Frequency / 1000.0) : now;

    public static int SkeletonsGliding => Skeletons.Count;

    // a skeleton with bones to glide and no modifier yet, added on main when the frame lands
    internal static void WantModifiers(SkeletonHook hook) => Wanted.Add(hook);

    internal static void Forget(SkeletonHook hook)
    {
        Skeletons.Remove(hook);
        Wanted.Remove(hook);
    }

    // main, a finished world frame
    public static void Landed()
    {
        long now = Now();
        if (s_landed != 0)
        {
            double ms = (now - s_landed) * 1000.0 / Stopwatch.Frequency;
            if (ms > 0.0 && ms < MaxIntervalMs)
                s_intervalMs = s_intervalMs < 0.0 ? ms : s_intervalMs + (ms - s_intervalMs) * IntervalSmoothing;
        }
        s_landed = now;
        // the origin moved with this frame, what rides with you goes where the frame put it in the same step
        if (Holding.Count > 0)
        {
            foreach (var (instance, held) in Holding)
            {
                if (Alive(instance, held.Owner))
                    RenderingServer.InstanceSetTransform(instance, held.To);
            }
            Holding.Clear();
        }
        long start = GlideStart(now);
        // everything else this frame moved starts its glide now, from wherever it is drawn
        if (Pending.Count > 0)
        {
            foreach (var (instance, next) in Pending)
            {
                if (!Alive(instance, next.Owner))
                {
                    Gliding.Remove(instance);
                    continue;
                }
                var from = next.From;
                if (Gliding.TryGetValue(instance, out var running))
                    from = running.From.InterpolateWith(running.To, Progress(running.Started, now));
                if ((next.To.Origin - from.Origin).LengthSquared() > JumpMetres * JumpMetres)
                {
                    Gliding.Remove(instance);
                    RenderingServer.InstanceSetTransform(instance, next.To);
                    continue;
                }
                Gliding[instance] = new Glide { From = from, To = next.To, Started = start, Owner = next.Owner };
            }
            Pending.Clear();
        }
        // the bones it pushed in the same step, see SkeletonHook.ViewBlend
        foreach (var hook in Skeletons)
            hook.LandViewHolds(now, start);
        foreach (var hook in Wanted)
            hook.LandViewHolds(now, start);
        if (!s_on)
        {
            Wanted.Clear();
            return;
        }
        foreach (var hook in Wanted)
        {
            hook.EnsureViewModifiers();
            Skeletons.Add(hook);
        }
        Wanted.Clear();
    }

    // rides with your view. everything in the overlay is placed off your view, the dash, the keyboard, popped out
    // panels, and everything under your own root moves with the body the origin follows, the context menu too
    internal static bool Carried(Lumora.Core.Slot slot)
    {
        var world = slot.World;
        if (world == null)
            return false;
        if (world.IsUserspace || world.Focus == Lumora.Core.World.WorldFocus.PrivateOverlay)
            return true;
        var root = slot.ActiveUserRoot;
        return root != null && ReferenceEquals(root, world.LocalUser?.Root);
    }

    // how far into its glide something started at started is, 1 = there
    internal static float Progress(long started, long now)
    {
        double length = s_intervalMs;
        if (length <= 0.0)
            return 1f;
        double at = (now - started) * 1000.0 / Stopwatch.Frequency / length;
        return at >= 1.0 ? 1f : at <= 0.0 ? 0f : (float)at;
    }

    // whoever places the instance, the world frame on its thread or main, never both at once. from = the pose drawn
    // before, the world pose of the last frame. it glides there once the frame lands, a glide still running carries on
    // till then
    // carried = it rides with your view, see Carried, it waits for the frame to land and goes there at once
    internal static void Moved(VisualInstance3D node, in Transform3D from, in Transform3D to, bool carried = false)
    {
        if (!s_on || !GodotObject.IsInstanceValid(node))
            return;
        var instance = node.GetInstance();
        if (!instance.IsValid)
            return;
        ulong owner = node.GetInstanceId();
        if (carried)
        {
            var drawn = from;
            if (Holding.TryGetValue(instance, out var held))
                drawn = held.Drawn;
            else if (Gliding.Remove(instance, out var running))
                drawn = running.From.InterpolateWith(running.To, Progress(running.Started, Now()));
            else if (Pending.TryGetValue(instance, out var queued))
                drawn = queued.From;
            Pending.Remove(instance);
            Holding[instance] = new Held { Drawn = drawn, To = to, Owner = owner };
            return;
        }
        var start = from;
        if (Holding.Remove(instance, out var waiting))
            start = waiting.Drawn;
        else if (Pending.TryGetValue(instance, out var queued))
            start = queued.From;
        Pending[instance] = new Next { From = start, To = to, Owner = owner };
    }

    // drawn where the frame wrote it from now on, a glide or a hold it had stops here, see RenderInPlace
    internal static void Settle(Rid instance)
    {
        if (!instance.IsValid)
            return;
        Gliding.Remove(instance);
        Holding.Remove(instance);
        Pending.Remove(instance);
    }

    // pre-draw every view frame, before the latch places your own parts
    internal static void Apply(HashSet<Rid>? latched)
    {
        if (!s_on)
            return;
        long now = Now();
        if (s_nowFrame == s_appliedFrame)
            return;
        s_appliedFrame = s_nowFrame;
        // the skeletons glided in their modifiers before this, bones at the end of their glide stop here
        if (Skeletons.Count > 0)
        {
            Quiet.Clear();
            foreach (var hook in Skeletons)
            {
                if (!hook.PruneViewBlend(now))
                    Quiet.Add(hook);
            }
            foreach (var hook in Quiet)
                Skeletons.Remove(hook);
        }
        // the world frame is still open and the origin still where the last one left it, so is what rides with you
        // a node freed since, a person who left with everything they wore, is dropped before the server hears of it
        Done.Clear();
        foreach (var (instance, held) in Holding)
        {
            if (!Alive(instance, held.Owner))
                Done.Add(instance);
            else if (latched == null || !latched.Contains(instance))
                RenderingServer.InstanceSetTransform(instance, held.Drawn);
        }
        foreach (var instance in Done)
            Holding.Remove(instance);
        // moved in the open frame with no glide running, still where it was drawn
        Done.Clear();
        foreach (var (instance, next) in Pending)
        {
            if (!Alive(instance, next.Owner))
                Done.Add(instance);
            else if (!Gliding.ContainsKey(instance) && (latched == null || !latched.Contains(instance)))
                RenderingServer.InstanceSetTransform(instance, next.From);
        }
        foreach (var instance in Done)
            Pending.Remove(instance);
        if (Gliding.Count == 0)
            return;
        Done.Clear();
        foreach (var (instance, glide) in Gliding)
        {
            if (!Alive(instance, glide.Owner))
            {
                Done.Add(instance);
                continue;
            }
            float at = Progress(glide.Started, now);
            if (latched == null || !latched.Contains(instance))
                RenderingServer.InstanceSetTransform(instance, at >= 1f ? glide.To : glide.From.InterpolateWith(glide.To, at));
            if (at >= 1f)
                Done.Add(instance);
        }
        foreach (var instance in Done)
            Gliding.Remove(instance);
    }

    private static void Finish()
    {
        foreach (var (instance, glide) in Gliding)
        {
            if (Alive(instance, glide.Owner))
                RenderingServer.InstanceSetTransform(instance, glide.To);
        }
        Gliding.Clear();
        foreach (var (instance, held) in Holding)
        {
            if (Alive(instance, held.Owner))
                RenderingServer.InstanceSetTransform(instance, held.To);
        }
        Holding.Clear();
        foreach (var (instance, next) in Pending)
        {
            if (Alive(instance, next.Owner))
                RenderingServer.InstanceSetTransform(instance, next.To);
        }
        Pending.Clear();
        foreach (var hook in Skeletons)
            hook.DropViewModifiers();
        foreach (var hook in Wanted)
            hook.DropViewModifiers();
        Skeletons.Clear();
        Wanted.Clear();
        s_landed = 0;
        s_intervalMs = -1.0;
    }
}
