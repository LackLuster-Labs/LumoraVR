// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Lumora.Core;
using Lumora.Core.Math;
using GodotEngine = Godot.Engine;
using LumoraEngine = Lumora.Core.Engine;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Fluids.Hooks;

// FramePreDraw is no clock, it stops when minimized and fires stray draws, so step only fresh blocks and re-lay from
// ledger after a gap
// desktop clock-down inflates timestamps 2-3x. pressed = headset, under 90% of frame cap for 2 s, or no cap known
// no godot in constructor or statics. at quit a read-back at device teardown crashes with exit 139 so closes wait
// first, fucking lovely -xlinka
public sealed class FluidGpuDevice : IFluidGpu
{
    public static readonly FluidGpuDevice Instance = new();

    // fps at or above which a desktop machine counts as drawing in real time
    public const int RealTimeFramesPerSecond = 27;
    public const ulong RealTimeWindowMs = 1000;
    // surface bounds snap outward to this grid so a creeping puddle doesn't reset its AABB every frame
    public const float BoundsSnap = 0.25f;
    // read-back bounds lag the particles by about two frames, grow by vmax over this many 90 Hz frames plus a pad
    public const float BoundsLeadFrames = 4f;
    public const float BoundsPad = 0.25f;
    // a draw gap this long with this many blocks packed and never stepped is a stall, see the header
    public const ulong StallMs = 1000;
    public const int StallBlocks = 3;

    private readonly Dictionary<World, FluidDeviceWorld> _worlds = new();
    private readonly List<World> _gone = new();
    private RenderingDevice? _device;
    private FluidGpuTier _autoTier = FluidGpuTier.None;
    private FluidGpuTier _tier = FluidGpuTier.None;
    private volatile bool _tierDirty;
    private bool _wasVr;
    private bool _settingsHooked;
    private bool _warming;
    private ulong _windowStartMs;
    private ulong _windowStartFrames;
    private double _framesPerSecond = 60;
    private bool _pressed = true;
    private bool _shortLast;
    private bool _minimized;
    private ulong _lastFrameMs;

    private FluidGpuDevice()
    {
    }

    public FluidGpuPath Path { get; private set; } = FluidGpuPath.Pending;

    // None on the GPU path = user picked view only, every world draws from the ledger and simulates nothing
    public FluidGpuTier Tier
    {
        get
        {
            if (Path != FluidGpuPath.Gpu)
                return FluidGpuTier.None;
            bool vr = InHeadset;
            if (_tierDirty || vr != _wasVr)
            {
                _tierDirty = false;
                _wasVr = vr;
                _tier = FluidQuality.Resolve(_autoTier);
            }
            return _tier;
        }
    }

    // tier the device check found, before the user's pick
    public FluidGpuTier AutoTier => _autoTier;

    public bool DrawingInRealTime
    {
        get
        {
            if (Path != FluidGpuPath.Gpu)
                return false;
            if (InHeadset)
                return true;
            if (_minimized)
                return false;
            SampleDrawing();
            return _framesPerSecond >= RealTimeFramesPerSecond;
        }
    }

    public double DrawnFramesPerSecond => _framesPerSecond;

    // frames short of time, see the header, sampled with the drawn frame rate
    public bool FramePressed
    {
        get
        {
            if (InHeadset)
                return true;
            SampleDrawing();
            return _pressed;
        }
    }

    // target frame rate, 0 when unknown, sampled with the drawn frame rate
    public int TargetFramesPerSecond { get; private set; }

    public string Status { get; private set; } = "pending";

    public int Worlds => _worlds.Count;

    // since device start, sub-frames recorded, draws with nothing to step, worlds closed
    public long Steps { get; private set; }

    public long IdleDraws { get; private set; }

    public long Closed { get; private set; }

    // worlds closed at quit after landing their read-backs, see the header
    public long ReadBacksDrained { get; private set; }

    // re-lays after a stale stretch, and seeds noticed through the solver's counter
    public long StaleReseeds { get; private set; }

    public long SeedWakes { get; private set; }

    // main window was minimized at the last draw
    public bool Minimized => _minimized;

    // Open returns null until true
    public bool KernelsReady => _device != null && FluidGpuPipelines.For(_device).Ready;

    public string KernelError { get; private set; } = string.Empty;

    // main thread ms of the last FramePreDraw, every world's recording included
    public double LastFrameMs { get; private set; }

    private static bool InHeadset => LumoraEngine.Current?.InputInterface?.IsVRActive == true;

    // engine is tearing down, its WorldManager disposes every world inside that state, so no frame gets drawn again
    private static bool Quitting => LumoraEngine.Current is { State: EngineState.ShuttingDown or EngineState.Disposed };

    public void BeginGpu(RenderingDevice device, FluidGpuTier tier)
    {
        _device = device;
        _autoTier = tier;
        _tierDirty = true;
        Path = FluidGpuPath.Gpu;
        HookSettings();
        _windowStartMs = Time.GetTicksMsec();
        _windowStartFrames = (ulong)GodotEngine.GetFramesDrawn();
        FluidSpace.FramePressed = () => Instance.FramePressed;
        var resolved = Tier;
        Status = resolved == FluidGpuTier.None
            ? $"GPU ready ({FluidPlatform.RendererName}), view only by choice"
            : $"GPU ready ({FluidPlatform.RendererName}, {resolved})";
        _warming = resolved != FluidGpuTier.None;
    }

    public void BeginViewOnly(string reason)
    {
        _device = null;
        _autoTier = FluidGpuTier.None;
        _tier = FluidGpuTier.None;
        _warming = false;
        Path = FluidGpuPath.ViewOnly;
        Status = $"view only ({reason})";
    }

    // user's pick can change mid-session from any thread on an account pull, tier gets re-read on next use
    private void HookSettings()
    {
        if (_settingsHooked)
            return;
        _settingsHooked = true;
        Settings.Changed += (key, _) =>
        {
            if (FluidQuality.IsQualityKey(key))
                _tierDirty = true;
        };
    }

    // frames drawn over the last full window. minimized draws nothing so the rate drops to zero even with
    // FramePreDraw, the usual counter, not firing
    private void SampleDrawing()
    {
        ulong now = Time.GetTicksMsec();
        ulong elapsed = now - _windowStartMs;
        if (elapsed < RealTimeWindowMs)
            return;
        ulong frames = (ulong)GodotEngine.GetFramesDrawn();
        _framesPerSecond = (frames - _windowStartFrames) * 1000.0 / elapsed;
        _windowStartMs = now;
        _windowStartFrames = frames;
        TargetFramesPerSecond = TargetRate();
        // needs two short windows in a row, one hitch like a shader compiling on first draw isnt pressure
        bool shortNow = TargetFramesPerSecond <= 0 || _framesPerSecond < 0.9 * TargetFramesPerSecond;
        _pressed = shortNow && (_shortLast || TargetFramesPerSecond <= 0);
        _shortLast = shortNow;
    }

    private void SampleWindow()
    {
        try
        {
            _minimized = DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized;
        }
        catch (Exception)
        {
            _minimized = false;
        }
    }

    private static int TargetRate()
    {
        int target = 0;
        try
        {
            var vsync = DisplayServer.WindowGetVsyncMode();
            if (vsync is DisplayServer.VSyncMode.Enabled or DisplayServer.VSyncMode.Adaptive)
            {
                float hz = DisplayServer.ScreenGetRefreshRate();
                if (hz > 0f)
                    target = (int)MathF.Round(hz);
            }
            int cap = GodotEngine.MaxFps;
            if (cap > 0)
                target = target > 0 ? Math.Min(target, cap) : cap;
        }
        catch (Exception)
        {
            target = 0;
        }
        return target;
    }

    public static void OnFramePreDraw() => Instance.Frame();

    private void Frame()
    {
        if (Path != FluidGpuPath.Gpu || _device == null)
            return;
        long started = Stopwatch.GetTimestamp();
        SampleDrawing();
        SampleWindow();
        ulong nowMs = Time.GetTicksMsec();
        bool gap = _lastFrameMs != 0 && nowMs - _lastFrameMs >= StallMs;
        _lastFrameMs = nowMs;
        if (_warming)
            Warm();
        _gone.Clear();
        foreach (var (world, gpu) in _worlds)
        {
            if (world.IsDestroyed || world.IsDisposed)
            {
                _gone.Add(world);
                continue;
            }
            var block = gpu.Block;
            if (gpu.Solver.Seeds != gpu.SeedsSeen)
            {
                gpu.SeedsSeen = gpu.Solver.Seeds;
                SeedWakes++;
                FluidSpace.Find(world)?.Wake();
            }
            if (gap && block.Sequence - gpu.Stepped >= StallBlocks && FluidSpace.Find(world) is { } stale)
            {
                gpu.Stepped = block.Sequence;
                gpu.StaleReseeds++;
                StaleReseeds++;
                stale.ReseedFromLedger();
                IdleDraws++;
                continue;
            }
            if (!FluidFramePacker.NextSubframe(block, ref gpu.Stepped, out float dt, out bool first))
            {
                IdleDraws++;
                gpu.IdleDraws++;
                if (block.Focused)
                    RecordResidue(gpu);
                continue;
            }
            FluidFramePacker.ApplySubframe(block, dt, first);
            Record(gpu, first);
        }
        foreach (var world in _gone)
            Close(world);
        LastFrameMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    // one kernel per drawn frame until all are made
    // a failed kernel puts the session on the view-only path like failing the gate, renderers draw the ledger instead
    private void Warm()
    {
        var pipelines = FluidGpuPipelines.For(_device!);
        if (pipelines.Ready)
        {
            _warming = false;
            return;
        }
        pipelines.CreateNext();
        if (pipelines.Failed)
        {
            _warming = false;
            KernelError = pipelines.Error;
            LumoraLogger.Warn($"Fluids: a solver kernel failed ({pipelines.Error}); this machine is view only");
            BeginViewOnly("kernel failed");
            foreach (var world in new List<World>(_worlds.Keys))
                Close(world);
        }
        else if (pipelines.Ready)
        {
            _warming = false;
        }
    }

    // one sub-frame of one world. a background block's repeat keeps the block sequence so the solver only re-runs the
    // sim, no upload, no command applied twice, no surface
    private void Record(FluidDeviceWorld gpu, bool first)
    {
        long started = Stopwatch.GetTimestamp();
        var solver = gpu.Solver;
        var block = gpu.Block;
        try
        {
            if (!first)
                gpu.Repeats++;
            bool surface = (block.Header.Flags & FluidFramePacker.FrameNoSurface) == 0;
            bool allDirty = surface && (gpu.SurfaceBehind || (first && ClearsWithoutTrace(block)));
            bool removed = surface && !allDirty && first && RemovedBox(block, out _removeMin, out _removeMax);

            gpu.Chain.Collect();
            gpu.Chain.Begin();
            bool stepped = solver.Step();
            gpu.ResourceError = string.Empty;
            bool residue = false;
            if (stepped && solver.LastDispatches > 0)
            {
                Steps++;
                gpu.Steps++;
                if (surface)
                {
                    gpu.LastSurfaceDispatches = RecordSurfaces(gpu, allDirty, removed);
                    FluidResidueRendererHook.RecordWorld(gpu.World);
                    residue = true;
                    gpu.SurfaceRecords++;
                    gpu.SurfaceBehind = false;
                }
                else
                {
                    gpu.LastSurfaceDispatches = 0;
                    gpu.SurfaceBehind = true;
                }
            }
            if (!residue && block.Focused)
                FluidResidueRendererHook.RecordWorld(gpu.World);
            gpu.Chain.End();
            // repeat sub-frames read none of these, the solver applies a block's commands once
            if (first && !block.Focused)
            {
                block.Commands.Clear();
                block.LedgerChanges.Clear();
            }
        }
        catch (Exception ex)
        {
            if (!gpu.LoggedFailure)
            {
                gpu.LoggedFailure = true;
                LumoraLogger.Error($"Fluids: a GPU step failed in '{gpu.World.Name}': {ex.Message}");
            }
            gpu.ResourceError = ex.Message;
        }
        gpu.LastMainMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private float3 _removeMin;
    private float3 _removeMax;

    private static void RecordResidue(FluidDeviceWorld gpu)
    {
        try
        {
            FluidResidueRendererHook.RecordWorld(gpu.World);
        }
        catch (Exception ex)
        {
            if (!gpu.LoggedFailure)
            {
                gpu.LoggedFailure = true;
                LumoraLogger.Error($"Fluids: the residue record failed in '{gpu.World.Name}': {ex.Message}");
            }
        }
    }

    // placeless removes and clears leave nothing to stamp the emptied bricks, so every brick re-extracts
    private static bool ClearsWithoutTrace(FluidFrameBlock block)
    {
        foreach (var c in block.Commands)
        {
            switch ((FluidGpuOp)c.Op)
            {
                case FluidGpuOp.ClearAll:
                case FluidGpuOp.Reseed:
                case FluidGpuOp.ClearOrigin:
                case FluidGpuOp.Evaporate:
                case FluidGpuOp.FadeOrigin:
                case FluidGpuOp.RemoveParticles:
                    return true;
            }
        }
        return false;
    }

    // world-space box round every Remove sphere this block, drains and Loom remove, for the surface dirty box
    private static bool RemovedBox(FluidFrameBlock block, out float3 min, out float3 max)
    {
        min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new float3(float.MinValue, float.MinValue, float.MinValue);
        bool any = false;
        var frames = block.Frames;
        foreach (var c in block.Commands)
        {
            if ((FluidGpuOp)c.Op != FluidGpuOp.Remove)
                continue;
            var center = new float3(c.A.x, c.A.y, c.A.z);
            float radius = c.A.w;
            int frame = c.System < (uint)block.Systems.Count ? (int)block.Systems[(int)c.System].Frame : 0;
            if (frame > 0 && frame < frames.Count)
            {
                var f = frames[frame];
                center = f.Position + f.Rotation * (center * f.Scale);
                radius *= MathF.Abs(f.Scale);
            }
            var r = new float3(radius, radius, radius);
            min = Min(min, center - r);
            max = Max(max, center + r);
            any = true;
        }
        return any;
    }

    // every FluidRenderer in the world, from the particle half the solver's frame ended on
    // a renderer draws its own system, a container's in that container's frame, or every system when it names none
    private int RecordSurfaces(FluidDeviceWorld gpu, bool allDirty, bool removed)
    {
        var hooks = FluidRendererHook.InWorld(gpu.World);
        if (hooks.Count == 0)
            return 0;
        var space = FluidSpace.Find(gpu.World);
        var block = gpu.Block;
        var root = WorldRootTransform(gpu.World);
        // render lane's view of the solver buffers, the device adds which system and which frame
        var source = FluidSurfaceSource.FromSolver(gpu.Solver);
        if (!source.Particles.IsValid)
            return 0;
        int dispatches = 0;
        for (int i = 0; i < hooks.Count; i++)
        {
            var hook = hooks[i];
            var renderer = hook.Owner;
            var pass = hook.Pass;
            if (pass == null || renderer == null || renderer.IsDestroyed || renderer.Slot is not { IsDestroyed: false } slot)
                continue;
            var system = renderer.System.Target;
            int index = space?.SystemIndex(system) ?? -1;
            int frame = index >= 0 ? space!.Packer.FrameOf(index) : 0;
            var local = source;
            local.System = index >= 0 ? (uint)index : FluidLayout.None;
            local.ToLocal = root * FrameTransform(block, frame);
            // surface cells follow the particles' actual spacing on this machine's tier
            if (system != null && space != null)
                pass.Spacing = system.SpacingOn(space.Tier);
            if (allDirty)
            {
                pass.MarkAllDirty();
                gpu.AllDirtyMarks++;
            }
            else if (removed)
            {
                pass.SetDirtyBox(0, ToSlotBox(slot, _removeMin, _removeMax));
            }
            if (space != null)
                FeedBounds(hook, space, system, index, slot, block);
            dispatches += hook.Record(local);
        }
        return dispatches;
    }

    private static Transform3D WorldRootTransform(World world)
        => world.GodotSceneRoot is Node3D node && GodotObject.IsInstanceValid(node) && node.IsInsideTree() ? node.GlobalTransform : Transform3D.Identity;

    // frame space to world, identity for the world, container pose for a container frame
    private static Transform3D FrameTransform(FluidFrameBlock block, int frame)
    {
        if (frame <= 0 || frame >= block.Frames.Count)
            return Transform3D.Identity;
        var f = block.Frames[frame];
        var basis = new Basis(new Quaternion(f.Rotation.x, f.Rotation.y, f.Rotation.z, f.Rotation.w)).Scaled(new Vector3(f.Scale, f.Scale, f.Scale));
        return new Transform3D(basis, new Vector3(f.Position.x, f.Position.y, f.Position.z));
    }

    private static void FeedBounds(FluidRendererHook hook, FluidSpace space, FluidSystem? system, int index, Slot slot, FluidFrameBlock block)
    {
        float3 min, max;
        bool moving;
        if (system != null && system.Slot is { IsDestroyed: false } systemSlot && system.Bounds.Value is var b && b.x > 0f && b.y > 0f && b.z > 0f)
        {
            var c = system.BoundsCenter.Value;
            var h = b * 0.5f;
            Corners(systemSlot, c - h, c + h, out min, out max);
            moving = index >= 0 && space.StatusOf(index).Awake > 0;
        }
        else if (!StatusBounds(space, index, block, out min, out max, out moving))
        {
            return;
        }
        var box = ToSlotBox(slot, min, max);
        var lo = box.Position;
        var hi = box.End;
        lo = new Vector3(MathF.Floor(lo.X / BoundsSnap), MathF.Floor(lo.Y / BoundsSnap), MathF.Floor(lo.Z / BoundsSnap)) * BoundsSnap;
        hi = new Vector3(MathF.Ceiling(hi.X / BoundsSnap), MathF.Ceiling(hi.Y / BoundsSnap), MathF.Ceiling(hi.Z / BoundsSnap)) * BoundsSnap;
        hook.SetBounds(new Aabb(lo, hi - lo), moving);
    }

    // world-space bounds of one system, every system when index is -1, from the last summary grown for lag
    private static bool StatusBounds(FluidSpace space, int index, FluidFrameBlock block, out float3 min, out float3 max, out bool moving)
    {
        min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new float3(float.MinValue, float.MinValue, float.MinValue);
        moving = false;
        bool any = false;
        int count = space.Systems.Count;
        for (int i = index >= 0 ? index : 0; i < (index >= 0 ? index + 1 : count); i++)
        {
            ref readonly var status = ref space.StatusOf(i);
            if (status.Live == 0 || !Finite(status.BoundsMin) || !Finite(status.BoundsMax))
                continue;
            float lead = MathF.Max(0f, float.IsFinite(status.Vmax) ? status.Vmax : 0f) * BoundsLeadFrames / 90f + BoundsPad;
            var grow = new float3(lead, lead, lead);
            var lo = status.BoundsMin - grow;
            var hi = status.BoundsMax + grow;
            int frame = space.Packer.FrameOf(i);
            if (frame > 0 && frame < block.Frames.Count)
            {
                var f = block.Frames[frame];
                FrameCorners(f, lo, hi, out lo, out hi);
            }
            min = Min(min, lo);
            max = Max(max, hi);
            moving |= status.Awake > 0;
            any = true;
        }
        return any;
    }

    // slot-local box to world box via its 8 corners
    private static void Corners(Slot slot, float3 lo, float3 hi, out float3 min, out float3 max)
    {
        min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new float3(float.MinValue, float.MinValue, float.MinValue);
        for (int k = 0; k < 8; k++)
        {
            var p = slot.LocalPointToGlobal(new float3((k & 1) != 0 ? hi.x : lo.x, (k & 2) != 0 ? hi.y : lo.y, (k & 4) != 0 ? hi.z : lo.z));
            min = Min(min, p);
            max = Max(max, p);
        }
    }

    private static void FrameCorners(in FluidFrameRecord f, float3 lo, float3 hi, out float3 min, out float3 max)
    {
        min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new float3(float.MinValue, float.MinValue, float.MinValue);
        for (int k = 0; k < 8; k++)
        {
            var p = new float3((k & 1) != 0 ? hi.x : lo.x, (k & 2) != 0 ? hi.y : lo.y, (k & 4) != 0 ? hi.z : lo.z);
            p = f.Position + f.Rotation * (p * f.Scale);
            min = Min(min, p);
            max = Max(max, p);
        }
    }

    // world box to slot-local box around its 8 corners
    private static Aabb ToSlotBox(Slot slot, float3 min, float3 max)
    {
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        for (int k = 0; k < 8; k++)
        {
            var p = slot.GlobalPointToLocal(new float3((k & 1) != 0 ? max.x : min.x, (k & 2) != 0 ? max.y : min.y, (k & 4) != 0 ? max.z : min.z));
            var v = new Vector3(p.x, p.y, p.z);
            lo = lo.Min(v);
            hi = hi.Max(v);
        }
        return new Aabb(lo, hi - lo);
    }

    private static bool Finite(float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static float3 Min(float3 a, float3 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y), MathF.Min(a.z, b.z));

    private static float3 Max(float3 a, float3 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y), MathF.Max(a.z, b.z));

    public IFluidGpuWorld? Open(World world)
    {
        if (Path != FluidGpuPath.Gpu || _device == null || world == null || world.IsDestroyed || Tier == FluidGpuTier.None)
            return null;
        if (_worlds.TryGetValue(world, out var gpu))
            return gpu;
        if (!FluidGpuPipelines.For(_device).Ready)
        {
            _warming = true;
            return null;
        }
        gpu = new FluidDeviceWorld(world, new FluidGpuSolver(_device));
        _worlds[world] = gpu;
        // ledger bin, reconcile and reseed kernels record through this solver from its first frame
        try
        {
            FluidLedgerKernels.Attach(gpu);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: the ledger kernels did not attach in '{world.Name}': {ex.Message}");
        }
        world.WhenDestroyed += Close;
        return gpu;
    }

    // device's record of a world, for the inspector
    public FluidDeviceWorld? WorldOf(World world) => world != null && _worlds.TryGetValue(world, out var gpu) ? gpu : null;

    public void Close(World world)
    {
        if (world == null)
            return;
        if (!_worlds.Remove(world, out var gpu))
            return;
        world.WhenDestroyed -= Close;
        Closed++;
        bool quitting = Quitting;
        try
        {
            if (quitting)
                LandReadBacks(gpu);
            gpu.Dispose();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: freeing '{world.Name}' on the device failed: {ex.Message}");
        }
        if (quitting && _worlds.Count == 0)
            FreeKernels();
    }

    // at quit one synchronous read waits on every frame so in-flight summary read-backs land here
    private void LandReadBacks(FluidDeviceWorld gpu)
    {
        var solver = gpu.Solver;
        var buffers = solver.Buffers;
        if (solver.Recorded == 0 || !buffers.Created)
            return;
        solver.Device.BufferGetData(buffers[FluidGpuBuffers.Counters], 0, 4);
        ReadBacksDrained++;
        LumoraLogger.Log($"Fluids: '{gpu.World.Name}' closed at quit; its read-backs landed first");
    }

    // kernels outlive every world, freed with the last one at quit while the device is still whole
    private void FreeKernels()
    {
        if (_device == null)
            return;
        _warming = false;
        try
        {
            FluidGpuPipelines.Forget(_device);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: freeing the solver kernels failed: {ex.Message}");
        }
    }
}
