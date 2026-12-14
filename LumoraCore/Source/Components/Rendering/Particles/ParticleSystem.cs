// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;
using SimEmitters = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

// runs per peer in its Space, the slots own space or the world frame, nothing on the wire. peers match through same
// seed and generator -xlinka
[ComponentCategory("Rendering")]
[DefaultUpdateOrder(3000)]
public sealed class ParticleSystem : ImplementableComponent, IInputUpdateReceiver, ICustomInspectorUI
{
    // a crash guard, not a look limit. buffers grow with what is in the air, this only stops a mistyped max from
    // asking for the machine's whole memory. there is no world budget, every system holds what it asks for -xlinka
    public const int MaxParticlesPerSystem = 1 << 20;

    [Group("Emission")]
    public readonly Sync<int> MaxParticles = new();
    public readonly Sync<float> EmissionRate = new();
    public readonly Sync<int> BurstCount = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> BurstInterval = new();
    // off, the rate and the timed bursts give nothing, what is in the air carries on and Emit still sends some out
    public readonly Sync<bool> Emitting = new();
    [Group("Shape")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> EmitterExtents = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SpawnHeight = new();
    [Group("Lifetime")]
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> Lifetime = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> LifetimeVariance = new();
    [Group("Size")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StartSize = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> EndSize = new();
    [Group("Motion")]
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> InitialSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> SpeedVariance = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> Spread = new();
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float> Gravity = new();
    [Group("Color")]
    public readonly Sync<colorHDR> StartColor = new();
    public readonly Sync<colorHDR> EndColor = new();
    public readonly Sync<float> EmissionStrength = new();

    // imported mesh needs an AssetRef since a provider decodes fuck all at zero refs, procedural is fine with a SyncRef
    // a bare SyncRef never loads and the sphere keeps drawing. asset wins when both are set - xlinka
    public readonly SyncRef<Component> ParticleMesh = new();

    public readonly AssetRef<MeshDataAsset> ParticleMeshAsset = new();

    public readonly AssetRef<MaterialAsset> Material = new();

    public readonly Sync<Lumora.Core.Assets.BlendMode> BlendMode = new();

    public readonly AssetRef<TextureAsset> Texture = new();

    public readonly Sync<bool> RenderParticles = new();

    // trail/ribbon texture, a streak almost never uses its particle's sprite. UVMode/TileLength do nothing without one
    public readonly AssetRef<TextureAsset> StrandTexture = new();

    [Group("Advanced")]
    public readonly Sync<int> Seed = new();
    public readonly Sync<int> RenderQueue = new();

    // metres. past it the hook stops drawing and the sim stops stepping. 0 = never stops -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance = new();

    // fade band before the cut. the sim keeps stepping through it and stops only past it, so nothing freezes on screen
    public const float ViewDistanceFadeMargin = 3f;

    // seconds, 0 = one variable step per frame. fixed keeps the effect the same across frame rates and same-seed
    // peers in step - xlinka
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> FixedTimeStep = new();

    // ignored below a few thousand particles, a few hundred once its modules show heavy, and by any system holding a
    // module that keeps per-particle state across a chunk. new systems on, saves keep whatever they had - xlinka
    public readonly Sync<bool> MultiThreaded = new();

    // true = StartSize stays the base under every module and the start/end envelope only gives way to size or colour
    // modules. false, what old saves load, means any look module retires the whole envelope - xlinka
    public readonly Sync<bool> LayeredLook = new();

    // System = live particles ride the slot, World = they stay where they were born and only new ones follow it
    // new systems World, saves from before it System - xlinka
    [Group("Space")]
    public readonly Sync<ParticleSpace> Space = new();

    // relative scale changes below this skip rebasing every particle
    private const float FrameScaleTolerance = 1e-5f;

    // a step only touches its own sim, sub-emission batches cross through a lock on the receiver. deferred to the end
    // of the worlds synchronous drain so parameters get pushed first and nobody sees a half-stepped world - xlinka
    public static bool ParallelSystemStepping = true;

    private static readonly ConditionalWeakTable<World, WorldStepBatch> StepBatches = new();

    // batches with steps still running on the pool
    private static readonly List<WorldStepBatch> OpenBatches = new();
    private static readonly List<WorldStepBatch> SettleScratch = new();

    // every system's step landed, for the draw side before it reads what the steps published. a world frame that
    // parked before its frame pass leaves its stream open while the view draws - xlinka
    public static void SettleSteps()
    {
        lock (OpenBatches)
        {
            if (OpenBatches.Count == 0)
                return;
            SettleScratch.Clear();
            SettleScratch.AddRange(OpenBatches);
        }
        foreach (var batch in SettleScratch)
            batch.Complete();
        SettleScratch.Clear();
    }

    private sealed class WorldStepBatch
    {
        private readonly World _world;
        private readonly List<ParticleSystem> _pending = new();
        private readonly Action _flush;
        private readonly ParticleStepScheduler _scheduler;
        private readonly ParticleStepStream _stream;
        private ParticleSystem[] _running = System.Array.Empty<ParticleSystem>();
        private ulong _frame = ulong.MaxValue;
        private bool _scheduled;
        // systems handed over last frame, what the next stream lays out room for
        private int _lastCount = 64;
        private int _count;
        // once a stream finished early this frame the rest wait for the flush, see Settle
        private bool _streamSpent;

        public WorldStepBatch(World world)
        {
            _world = world;
            _flush = Flush;
            _scheduler = new ParticleStepScheduler(StepOne);
            _stream = new ParticleStepStream(static system => system.RunQueuedStep());
            // the stream keeps stepping through scripts and components and gets waited out after the changes, anything
            // in there touching a stepping sim has to Settle first - xlinka
            world.AddFramePass(Complete);
        }

        public void Enqueue(ParticleSystem system, ulong frame)
        {
            // flush runs in the drain that queued it, a batch from an earlier frame means that drain never got to it
            // flush it here or those systems stay a frame behind for good - xlinka
            if (frame != _frame)
            {
                if (_scheduled && _pending.Count > 0)
                    Flush();
                Complete();
                _streamSpent = false;
            }
            _frame = frame;
            // frame stamp not a list search, three hundred systems were each searching a list of three hundred - xlinka
            if (system._batchedFrame == frame && ReferenceEquals(system._batchedBy, this))
                return;
            system._batchedFrame = frame;
            system._batchedBy = this;
            _count++;
            // its parameters are in, the pool can step it while the world thread pushes the next one
            if (!Streams() || !OfferToStream(system))
                _pending.Add(system);
            if (!_scheduled)
            {
                _scheduled = true;
                _world.RunSynchronously(_flush);
            }
        }

        private bool Streams() => ParallelSystemStepping && !_streamSpent && Environment.ProcessorCount > 1
            && !_world.IsDisposed && !_world.IsDestroyed && _world.State == World.WorldState.Running;

        private bool OfferToStream(ParticleSystem system)
        {
            if (!_stream.IsOpen)
            {
                _stream.Open(System.Math.Max(64, _lastCount * 2));
                lock (OpenBatches)
                    OpenBatches.Add(this);
            }
            return _stream.Offer(system);
        }

        // the world's frame pass after the changes, and anyone who needs every step landed now
        public void Complete()
        {
            if (_count > 0)
                _lastCount = _count;
            _count = 0;
            if (_stream.IsOpen)
                FinishStream();
        }

        // without this the next flush can step on a pool thread while OnDestroy frees the simulation, a right mess -xlinka
        public void Remove(ParticleSystem system)
        {
            Settle();
            _pending.Remove(system);
            if (ReferenceEquals(system._batchedBy, this))
                system._batchedBy = null;
        }

        // anything that changes a system's simulation outside its own input pass waits out the stream first, the
        // ones handed over later this frame go to the flush instead - xlinka
        public void Settle()
        {
            if (!_stream.IsOpen)
                return;
            _streamSpent = true;
            FinishStream();
        }

        private void FinishStream()
        {
            try
            {
                if (_world.IsDisposed || _world.IsDestroyed || _world.State != World.WorldState.Running)
                    _stream.Abandon();
                else
                    _stream.Finish();
            }
            finally
            {
                lock (OpenBatches)
                    OpenBatches.Remove(this);
            }
        }

        private void Flush()
        {
            _scheduled = false;
            int count = _pending.Count;
            if (count == 0)
                return;

            // copy the list out before stepping so a system destroyed mid-flush can't shift the indices the loop walks
            if (_running.Length < count)
                _running = new ParticleSystem[System.Math.Max(count, 8)];
            _pending.CopyTo(_running, 0);
            _pending.Clear();

            // world past Running is tearing down, the pass freeing every simulation is a few steps behind this drain on
            // the same thread. fanning a step onto the pool here only races that teardown - xlinka
            if (_world.IsDisposed || _world.IsDestroyed || _world.State != World.WorldState.Running)
            {
                System.Array.Clear(_running, 0, count);
                return;
            }

            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                if (count >= 2 && ParallelSystemStepping)
                {
                    _scheduler.Run(count);
                }
                else
                {
                    for (int i = 0; i < count; i++)
                        StepOne(i);
                }
            }
            finally
            {
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                if (took > SlowFlushTicks)
                    NoteSlow(count, took);
                System.Array.Clear(_running, 0, count);
            }
        }

        // a flush the world waits on that ran long names its slowest step, at most once every half minute. the slow
        // frame line only ever said the flush - xlinka
        private static readonly long SlowFlushTicks = System.Diagnostics.Stopwatch.Frequency / 50;
        private long _slowNotedAt;

        private void NoteSlow(int count, long took)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_slowNotedAt != 0 && now - _slowNotedAt < System.Diagnostics.Stopwatch.Frequency * 30)
                return;
            _slowNotedAt = now;
            ParticleSystem? slowest = null;
            int particles = 0;
            for (int i = 0; i < count; i++)
            {
                if (_running[i] is not { } system)
                    continue;
                particles += system.ParticleCount;
                if (slowest == null || system._stepTicks > slowest._stepTicks)
                    slowest = system;
            }
            double ms = took * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            double worst = (slowest?._stepTicks ?? 0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Logging.Logger.Log($"ParticleSystem: {count} systems stepped while the world waited, {ms:F0} ms, {particles} particles; slowest '{slowest?.Slot?.Name.Value}' "
                + $"{worst:F0} ms with {slowest?.ParticleCount ?? 0}");
        }

        private void StepOne(int index) => _running[index]?.RunQueuedStep();
    }

    private WorldStepBatch? _stepBatch;
    private World? _stepBatchWorld;
    // the frame this system was last handed to its world's batch, see WorldStepBatch.Enqueue
    private ulong _batchedFrame = ulong.MaxValue;
    private WorldStepBatch? _batchedBy;
    private float _queuedDelta;
    private bool _stepErrorLogged;

    private ParticleSimulation? _sim;
    private PositionIntegrator? _positionSim;
    private RotationIntegrator? _rotationSim;
    private FallForce? _gravity;
    private SizeColorEnvelope? _envelope;
    private DiscSprayEmitter? _builtinEmitter;

    // resolved when bindings change. null = none attached, the renderer skips that pass
    private TrailSim? _trails;
    private RibbonSim? _ribbons;
    private ParticleTrails? _trailsLook;
    private ParticleRibbons? _ribbonsLook;
    private ParticleFlipbookModule? _flipbook;
    private ParticleLighting? _lights;

    private readonly List<ParticleEmitterBase> _emitters = new();
    private readonly List<ParticleModuleBase> _modules = new();
    private readonly List<ParticleRendererBase> _renderers = new();
    private bool _bindingsDirty = true;
    private bool _hasRotationOutput;
    private bool _registered;
    private int _lastSeed;
    private int _grantedCapacity;
    private float _burstTimer;
    private float _builtinAccumulator;

    // bursts asked for on this machine, waiting for the next step. a burst at a point goes out on a step of its own
    private int _emitNow;
    private readonly Queue<(float3 World, int Count)> _emitAt = new();

    // space of the buffered particles and the world frame scale, see ApplySpace
    private bool _spaceApplied;
    private ParticleSpace _appliedSpace;
    private float _frameScale = 1f;

    private static readonly float3[] EmptyFloat3 = System.Array.Empty<float3>();
    private static readonly floatQ[] EmptyFloatQ = System.Array.Empty<floatQ>();
    private static readonly colorHDR[] EmptyColor = System.Array.Empty<colorHDR>();
    private static readonly float[] EmptyFloat = System.Array.Empty<float>();
    private static readonly ParticleLightCandidate[] EmptyLights = System.Array.Empty<ParticleLightCandidate>();

    public int ParticleCount => _sim?.ParticleCount ?? 0;

    // the system's own max, past the crash guard only for a mistyped one
    public int Capacity => _grantedCapacity;

    public int ModuleCount => _sim?.ModuleCount ?? 0;

    public int EmitterCount => _sim?.EmitterCount ?? 0;

    // bumped once per completed step, the hook skips frames that didn't change
    public int RenderVersion { get; private set; }

    public float3[] RenderPositions => _sim?.RenderData.Positions.Array ?? EmptyFloat3;

    public float3[] RenderSizes => _sim?.RenderData.Sizes.Array ?? EmptyFloat3;

    public colorHDR[] RenderColors => _sim?.RenderData.Colors.Array ?? EmptyColor;

    public floatQ[] RenderRotations => _sim?.RenderData.Rotations.Array ?? EmptyFloatQ;

    // true once something rotates particles, the hook skips the math otherwise
    public bool HasRotations => _rotationSim != null || _hasRotationOutput;

    // sim space units per second, valid [0, ParticleCount), only read on the thread that steps - xlinka
    public ReadOnlySpan<float3> RenderVelocities => _positionSim != null ? _positionSim.Velocities : default;

    // seconds, whole life and whats left of it, for renderers sorting by age
    public ReadOnlySpan<float> RenderLifetimes => _sim != null ? _sim.StartingLifetimes : default;

    public ReadOnlySpan<float> RenderLifeLeft => _sim != null ? _sim.CurrentLifetimes : default;

    // renderer components bound to this system. none bound = the built-in draw, any bound = only they draw
    public int RendererCount => _renderers.Count;

    public ParticleRendererBase GetRenderer(int index) => _renderers[index];

    // bumped when a renderer joins or leaves
    public int RendererSetVersion { get; private set; }

    // sim space, world when the output has InWorld, expand through StrandSmoother. null without a trail module - xlinka
    public ParticleStrandOutput? TrailStrands => _trails?.Output;

    public ParticleStrandOutput? RibbonStrands => _ribbons?.Output;

    public ParticleTrails? TrailsLook => _trailsLook;

    public ParticleRibbons? RibbonsLook => _ribbonsLook;

    // fractional sheet frame per particle, valid [0, ParticleCount), empty with no flipbook
    public float[] RenderFrames => _flipbook?.FrameArray ?? EmptyFloat;

    public bool HasFlipbook => _flipbook != null;

    public int FlipbookColumns => _flipbook?.ResolvedColumns ?? 1;

    public int FlipbookRows => _flipbook?.ResolvedRows ?? 1;

    public int FlipbookFrameCount => _flipbook?.ResolvedFrameCount ?? 1;

    // how many tiles a frame blends round within, a row for a single-row loop, the whole sheet otherwise
    public int FlipbookWrapSpan => _flipbook?.WrapSpan ?? 1;

    // rank descending, valid [0, LightCandidateCount)
    // the renderer has to apply the hysteresis from ParticleLighting itself - xlinka
    public ParticleLightCandidate[] LightCandidates => _lights?.Candidates ?? EmptyLights;

    public int LightCandidateCount => _lights?.CandidateCount ?? 0;

    // authored max not this frame's count, the renderer sizes its light pool off it so the pool never resizes - xlinka
    public int MaxLightCandidates => _lights?.MaxLights ?? 0;

    // the space what the buffers hold is in right now, which lags a Space edit until the next step
    public bool IsWorldSpace => (_spaceApplied ? _appliedSpace : Space.Value) == ParticleSpace.World;

    // the slots matrix in System space, a uniform scale about the world origin in World space
    // every render buffer, strand and light candidate is in sim space - xlinka
    public float4x4 SimulationToWorld => _sim != null ? _sim.GlobalTransform
        : IsWorldSpace ? float4x4.Scale(_frameScale) : Slot.LocalToWorld;

    public float4x4 WorldToSimulation => _sim != null ? _sim.WorldToSimulation
        : IsWorldSpace ? float4x4.Scale(1f / _frameScale) : Slot.WorldToLocal;

    // World space = metres one simulation unit is worth, the systems own scale when the frame was last set. 1 in System
    public float SimulationScale => IsWorldSpace ? _frameScale : 1f;

    // where the live particles are, simulation space, grown by the largest particle. measured in World space only
    public bool TryGetSimulationBounds(out float3 min, out float3 max)
    {
        var sim = _sim;
        if (sim == null || !sim.HasBounds || sim.ParticleCount == 0)
        {
            min = max = float3.Zero;
            return false;
        }
        min = sim.BoundsMin;
        max = sim.BoundsMax;
        return true;
    }

    // modules on their own slot read their centre through this
    // System space keeps the slot inverse so old setups match to the bit - xlinka
    internal float3 WorldPointToSimulation(in float3 world)
    {
        if (!IsWorldSpace)
            return Slot.GlobalPointToLocal(world);
        return _sim != null ? _sim.WorldToSimulation.MultiplyPoint(world) : world / _frameScale;
    }

    public override void OnInit()
    {
        base.OnInit();

        RenderParticles.Value = true;
        Emitting.Value = true;
        MaxParticles.Value = 360;
        EmissionRate.Value = 18f;
        BurstCount.Value = 5;
        BurstInterval.Value = 0.42f;
        EmitterExtents.Value = new float3(24.5f, 0f, 24.5f);
        SpawnHeight.Value = 0.035f;
        Lifetime.Value = 0.72f;
        LifetimeVariance.Value = 0.18f;
        StartSize.Value = 0.065f;
        EndSize.Value = 0.018f;
        InitialSpeed.Value = 1.25f;
        SpeedVariance.Value = 0.45f;
        Spread.Value = 0.34f;
        Gravity.Value = -1.15f;
        StartColor.Value = new colorHDR(0.90f, 1.00f, 0.94f, 0.95f);
        EndColor.Value = new colorHDR(1.00f, 0.56f, 0.88f, 0.0f);
        EmissionStrength.Value = 1.4f;
        // OnInit runs on every peer and the host never resends unchanged values, so a random seed differs per peer, fun
        // the RefID is the one thing they all share and it still differs per system - xlinka
        Seed.Value = SeedFrom(ReferenceID.RawValue);
        RenderQueue.Value = 60;
        FixedTimeStep.Value = 0f;
        MaxViewDistance.Value = 0f;
        LayeredLook.Value = true;
        Space.Value = ParticleSpace.World;
        MultiThreaded.Value = true;
    }

    // OnInit runs before a load too so a save from before LayeredLook would come up layered and its tuned sizes shrink
    // those keep the old look. same for Space, anything built before it rode its slot - xlinka
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!LayeredLook.ValueCameFromData)
            LayeredLook.Value = false;
        if (!Space.ValueCameFromData)
            Space.Value = ParticleSpace.System;
        if (!MultiThreaded.ValueCameFromData)
            MultiThreaded.Value = false;
    }

    internal static int SeedFrom(ulong referenceId)
    {
        ulong mixed = (referenceId + 0x9E3779B97F4A7C15UL) * 0xBF58476D1CE4E5B9UL;
        mixed ^= mixed >> 31;
        int seed = (int)(mixed >> 33);
        return seed == 0 ? 1 : seed;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder == -3000)
            UpdateOrder = 3000;

        var input = Engine.Current?.InputInterface;
        if (input != null)
        {
            input.RegisterInputEventReceiver(this);
            _registered = true;
        }
    }

    public override void OnDestroy()
    {
        if (_registered)
            Engine.Current?.InputInterface?.UnregisterInputEventReceiver(this);
        // off the batch before the sim is freed, not after
        _stepBatch?.Remove(this);
        _stepBatch = null;
        _stepBatchWorld = null;
        _sim?.Dispose();
        _sim = null;
        base.OnDestroy();
    }

    internal void RegisterEmitter(ParticleEmitterBase emitter)
    {
        if (_emitters.Contains(emitter))
            return;
        _emitters.Add(emitter);
        _bindingsDirty = true;
    }

    // tear the sim object down here, once its off the list the SyncBindings sweep never sees it and it just keeps
    // bloody running -xlinka
    internal void UnregisterEmitter(ParticleEmitterBase emitter)
    {
        if (!_emitters.Remove(emitter))
            return;
        if (emitter.SimEmitter != null)
        {
            _stepBatch?.Settle();
            _sim?.RemoveEmitter(emitter.SimEmitter);
            emitter.SimEmitter = null;
        }
        _bindingsDirty = true;
    }

    internal void RegisterModule(ParticleModuleBase module)
    {
        if (_modules.Contains(module))
            return;
        _modules.Add(module);
        _bindingsDirty = true;
    }

    internal void UnregisterModule(ParticleModuleBase module)
    {
        if (!_modules.Remove(module))
            return;
        if (module.SimModule != null)
        {
            _stepBatch?.Settle();
            _sim?.RemoveModule(module.SimModule);
            module.SimModule = null;
        }
        _bindingsDirty = true;
    }

    internal void RegisterRenderer(ParticleRendererBase renderer)
    {
        if (_renderers.Contains(renderer))
            return;
        _renderers.Add(renderer);
        RendererSetVersion++;
        MarkChangeDirty();
    }

    internal void UnregisterRenderer(ParticleRendererBase renderer)
    {
        if (!_renderers.Remove(renderer))
            return;
        RendererSetVersion++;
        if (!IsDestroyed)
            MarkChangeDirty();
    }

    // created on first update, null before that and after destruction
    internal ParticleSimulation? Simulation => _sim;

    public void BeforeInputUpdate() { }

    public void AfterInputUpdate()
    {
        if (IsDestroyed || !Enabled)
            return;

        if (World?.Focus == World.WorldFocus.Background)
            return;

        if (IsBeyondViewDistance())
            return;

        EnsureSimulation();
        var sim = _sim!;

        if (Seed.Value != _lastSeed)
        {
            _lastSeed = Seed.Value;
            sim.Reseed(_lastSeed == 0 ? 1 : _lastSeed);
            sim.Clear();
            _builtinAccumulator = 0f;
            _burstTimer = 0f;
        }

        float dt = System.Math.Clamp(World?.Time.SmoothDelta ?? (1f / 60f), 0f, 0.05f);

        SyncBindings();
        PushSystemParameters(dt);
        PushSubsystemParameters(dt);

        var world = World;
        if (world == null || world.State != World.WorldState.Running || world.IsDisposed)
        {
            // outside a running world there's no drain to hand the step to, step inline
            sim.Update(dt);
            Publish(sim);
            return;
        }

        if (!ReferenceEquals(_stepBatchWorld, world))
        {
            _stepBatchWorld = world;
            _stepBatch = StepBatches.GetValue(world, static w => new WorldStepBatch(w));
        }
        _queuedDelta = dt;
        _stepBatch!.Enqueue(this, world.Time.UpdateIndex);
    }

    // an empty cloud that stays empty has nothing new to draw, so its draws keep what they packed instead of packing
    // and sending nothing again every frame. the step that empties it still goes out -xlinka
    private bool _publishedEmpty;

    private void Publish(ParticleSimulation sim)
    {
        bool empty = sim.ParticleCount == 0;
        if (!empty || !_publishedEmpty)
            RenderVersion = sim.RenderVersion;
        _publishedEmpty = empty;
    }

    // what this system's last step took, for the batch's slow flush line
    private long _stepTicks;

    // runs on a pool thread when the batch goes parallel, touch only the sim and what this system publishes
    private void RunQueuedStep()
    {
        var sim = _sim;
        if (sim == null || sim.IsDisposed || IsDestroyed)
            return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            sim.Update(_queuedDelta);
            Publish(sim);
            _stepTicks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
        }
        catch (Exception ex)
        {
            if (!_stepErrorLogged)
            {
                _stepErrorLogged = true;
                Logging.Logger.Error($"ParticleSystem: simulation step failed (RefID {ReferenceID}): {ex}");
            }
        }
    }

    // head not camera, the renderers visibility range measures from it too and a mismatch pops a frozen puff back on
    // no head = keep simulating. the light pool calls this too or promoted lights burn on with no range - xlinka
    public bool IsBeyondViewDistance()
    {
        float distance = MaxViewDistance.Value;
        if (distance <= 0f)
            return false;

        var head = World?.LocalUser?.Root?.HeadSlot;
        if (head == null || head.IsDestroyed)
            return false;

        float cutoff = distance + ViewDistanceFadeMargin;
        var eye = head.GlobalPosition;
        if ((Slot.GlobalPosition - eye).LengthSquared <= cutoff * cutoff)
            return false;
        // a World systems cloud can be far from its slot, standing in what it left behind keeps it running
        if (!IsWorldSpace || !TryGetSimulationBounds(out var min, out var max))
            return true;
        // box first then the particles, one box round two clouds far apart keeps a viewer between them in range of both
        // distances in sim units so no per-particle transform - xlinka
        float s = _frameScale;
        var local = eye / s;
        float reach = cutoff / s;
        var nearest = new float3(
            System.Math.Clamp(local.x, min.x, max.x),
            System.Math.Clamp(local.y, min.y, max.y),
            System.Math.Clamp(local.z, min.z, max.z));
        if ((nearest - local).LengthSquared > reach * reach)
            return true;
        var positions = RenderPositions;
        var sizes = RenderSizes;
        int count = System.Math.Min(ParticleCount, System.Math.Min(positions.Length, sizes.Length));
        for (int i = 0; i < count; i++)
        {
            var size = sizes[i];
            float r = reach + MathF.Max(MathF.Abs(size.x), MathF.Max(MathF.Abs(size.y), MathF.Abs(size.z)));
            if ((positions[i] - local).LengthSquared <= r * r)
                return false;
        }
        return true;
    }

    private void EnsureSimulation()
    {
        if (_sim != null)
            return;

        _lastSeed = Seed.Value;
        _sim = new ParticleSimulation(_lastSeed == 0 ? 1 : _lastSeed);

        // built-ins first to sort ahead of component modules in a phase, gravity runs before attached forces
        _positionSim = _sim.AddModule<PositionIntegrator>();
        _positionSim.OrderOffset = -1;
        _gravity = _sim.AddModule<FallForce>();
        _gravity.OrderOffset = -1;
        _envelope = _sim.AddModule<SizeColorEnvelope>();
        _envelope.OrderOffset = -1;
        _bindingsDirty = true;
    }

    // only runs when something was actually attached, detached, or destroyed
    private void SyncBindings()
    {
        if (!_bindingsDirty)
            return;
        _bindingsDirty = false;
        var sim = _sim!;

        for (int i = _emitters.Count - 1; i >= 0; i--)
        {
            var component = _emitters[i];
            if (component.IsDestroyed)
            {
                if (component.SimEmitter != null)
                {
                    sim.RemoveEmitter(component.SimEmitter);
                    component.SimEmitter = null;
                }
                _emitters.RemoveAt(i);
                continue;
            }
            if (component.SimEmitter == null)
            {
                var emitter = component.CreateSimEmitter();
                sim.AddEmitter(emitter);
                component.SimEmitter = emitter;
            }
        }

        for (int i = _modules.Count - 1; i >= 0; i--)
        {
            var component = _modules[i];
            if (component.IsDestroyed)
            {
                if (component.SimModule != null)
                {
                    sim.RemoveModule(component.SimModule);
                    component.SimModule = null;
                }
                _modules.RemoveAt(i);
                continue;
            }
            if (component.SimModule == null)
            {
                var module = component.CreateSimModule();
                sim.AddModule(module);
                component.SimModule = module;
            }
            component.SimModule!.OrderOffset = i;
        }

        // built-in envelope stays on, it yields per channel to any module that takes that channel over
        bool needsRotation = false;
        _hasRotationOutput = false;
        _trails = null;
        _ribbons = null;
        _trailsLook = null;
        _ribbonsLook = null;
        _flipbook = null;
        _lights = null;
        for (int i = 0; i < _modules.Count; i++)
        {
            var component = _modules[i];
            needsRotation |= component.RequiresRotationSimulation;
            _hasRotationOutput |= component.ProducesRotation;

            switch (component.SimModule)
            {
                case TrailSim trails:
                    _trails = trails;
                    _trailsLook = component as ParticleTrails;
                    break;
                case RibbonSim ribbons:
                    _ribbons = ribbons;
                    _ribbonsLook = component as ParticleRibbons;
                    break;
                case ParticleFlipbookModule flipbook:
                    _flipbook = flipbook;
                    break;
                case ParticleLighting lights:
                    _lights = lights;
                    break;
            }
        }
        // rotation module is added on demand and kept, detaching it freezes spinning particles mid-spin
        if (needsRotation && _rotationSim == null)
        {
            _rotationSim = sim.AddModule<RotationIntegrator>();
            _rotationSim.OrderOffset = -1;
        }

        SyncBuiltinEmitter();
    }

    // on exactly while no emitter component is feeding this system
    private void SyncBuiltinEmitter()
    {
        var sim = _sim!;
        bool wantBuiltin = _emitters.Count == 0;
        if (wantBuiltin == (_builtinEmitter != null))
            return;

        if (wantBuiltin)
        {
            _builtinEmitter = sim.AddEmitter<DiscSprayEmitter>();
        }
        else
        {
            sim.RemoveEmitter(_builtinEmitter!);
            _builtinEmitter = null;
        }
    }

    private void PushSystemParameters(float dt)
    {
        var sim = _sim!;

        _grantedCapacity = System.Math.Clamp(MaxParticles.Value, 1, MaxParticlesPerSystem);
        sim.MaxParticleCount = _grantedCapacity;

        sim.FixedTimeStep = System.Math.Clamp(FixedTimeStep.Value, 0f, 0.1f);
        sim.JobScheduler = MultiThreaded.Value ? ParallelJobScheduler.Instance : InlineJobScheduler.Instance;
        ApplySpace(sim);

        // world up in the sims own axes, so a tilted System space system still falls down. strength stays in system units
        _gravity!.Axis = SimulationUp(sim);
        _gravity.Magnitude = Gravity.Value;

        var envelope = _envelope!;
        envelope.StartSize = MathF.Max(0.001f, StartSize.Value);
        envelope.EndSize = MathF.Max(0.001f, EndSize.Value);
        envelope.StartColor = StartColor.Value;
        envelope.EndColor = EndColor.Value;
        envelope.Layered = LayeredLook.Value;

        if (_builtinEmitter != null)
            PushBuiltinEmitter(dt);
    }

    // world simulation uses slot scale as its unit conversion
    // rebase live particles on scale changes and retain the last scale when it reaches zero - xlinka
    private void ApplySpace(ParticleSimulation sim)
    {
        var space = Space.Value;
        var slotToWorld = Slot.LocalToWorld;
        float4x4 toWorld;
        float scale = _frameScale;
        if (space == ParticleSpace.World)
        {
            float own = UniformScaleOf(slotToWorld);
            bool sameFrame = _spaceApplied && _appliedSpace == ParticleSpace.World;
            if (own > 0f && (!sameFrame || MathF.Abs(own / _frameScale - 1f) > FrameScaleTolerance))
                scale = own;
            else if (!sameFrame && !(own > 0f))
                scale = 1f;
            toWorld = float4x4.Scale(scale);
        }
        else
        {
            toWorld = slotToWorld;
        }

        // System space follows its slot anyway, only a change of space or world frame scale moves anything - xlinka
        bool rebase = _spaceApplied && (space != _appliedSpace || (space == ParticleSpace.World && scale != _frameScale));
        // done by the step itself, on its own thread when the world steps systems side by side
        if (rebase)
            sim.QueueRebase(toWorld.Inverse * sim.GlobalTransform);

        sim.GlobalTransform = toWorld;
        sim.TrackBounds = space == ParticleSpace.World;
        _spaceApplied = true;
        _appliedSpace = space;
        _frameScale = scale;
    }

    // a slot scaled flat on an axis can leave nothing to point along, then plain up
    private static float3 SimulationUp(ParticleSimulation sim)
    {
        var up = sim.WorldToSimulation.MultiplyVector(float3.Up);
        float length = up.Length;
        return float.IsFinite(length) && length > 1e-6f ? up / length : float3.Up;
    }

    // 0 for a slot scaled to nothing or broken, so callers can tell
    private static float UniformScaleOf(in float4x4 matrix)
    {
        float scale = MathF.Cbrt(MathF.Abs(matrix.Determinant));
        return float.IsFinite(scale) && scale > 1e-6f ? scale : 0f;
    }

    // an emitter on a slot scaled to nothing piles every particle on one point at zero speed
    // in World space they'd stay there, so it emits nothing - xlinka
    private bool EmitsFrom(Slot slot) => !IsWorldSpace || UniformScaleOf(slot.LocalToWorld) > 0f;

    // rate plus timed bursts, whole particles from a carried accumulator plus a burst every BurstInterval seconds
    private void PushBuiltinEmitter(float dt)
    {
        var emitter = _builtinEmitter!;
        emitter.Extents = EmitterExtents.Value;
        emitter.SpawnHeight = SpawnHeight.Value;
        emitter.Speed = InitialSpeed.Value;
        emitter.SpeedVariance = SpeedVariance.Value;
        emitter.Spread = Spread.Value;
        emitter.Lifetime = Lifetime.Value;
        emitter.LifetimeVariance = LifetimeVariance.Value;
        // the disc sits on this slot, in World space its placed into the world frame like any emitter
        emitter.Transform = IsWorldSpace ? _sim!.WorldToSimulation * Slot.LocalToWorld : float4x4.Identity;

        _builtinAccumulator += MathF.Max(0f, EmissionRate.Value) * dt;
        int emit = (int)_builtinAccumulator;
        _builtinAccumulator -= emit;

        float burstInterval = BurstInterval.Value;
        int burstCount = System.Math.Clamp(BurstCount.Value, 0, 64);
        if (burstInterval > 0f && burstCount > 0)
        {
            _burstTimer += dt;
            while (_burstTimer >= burstInterval)
            {
                emit += burstCount;
                _burstTimer -= burstInterval;
            }
        }
        if (!Emitting.Value)
            emit = 0;
        emit += _emitNow;
        _emitNow = 0;
        if (_emitAt.Count > 0)
        {
            // the step's own particles wait for the next one, this one sends the burst from its point
            var (world, count) = _emitAt.Dequeue();
            _emitNow += emit;
            emitter.Extents = float3.Zero;
            emitter.SpawnHeight = 0f;
            emitter.Transform = IsWorldSpace ? _sim!.WorldToSimulation * float4x4.Translate(world) : float4x4.Translate(Slot.GlobalPointToLocal(world));
            emitter.WantsToEmitCount = count;
            return;
        }
        emitter.WantsToEmitCount = EmitsFrom(Slot) ? emit : 0;
    }

    // unconditional not dirty-flagged, its a handful of field copies against a per-particle sim and a missed push
    // would silently do nothing till the next unrelated edit - xlinka
    private void PushSubsystemParameters(float dt)
    {
        var systemSlot = Slot;
        bool world = IsWorldSpace;
        var toSimulation = _sim!.WorldToSimulation;

        bool sent = false;
        for (int i = 0; i < _emitters.Count; i++)
        {
            var component = _emitters[i];
            var emitter = component.SimEmitter;
            if (emitter == null)
                continue;
            if (component.IsDestroyed)
            {
                _bindingsDirty = true;
                continue;
            }
            // emitter slot to simulation space, the system slots local space or the world frame
            var toSystem = world ? toSimulation * component.Slot.LocalToWorld : component.Slot.GetLocalToSpaceMatrix(systemSlot);
            component.PushParameters(emitter, in toSystem);
            int count = component.ConsumeEmissionCount(dt);
            int wants = !Emitting.Value || world && !EmitsFrom(component.Slot) ? 0 : count;
            if (!sent && component.Enabled && component.Slot.IsActive)
            {
                sent = true;
                wants = WithCalledEmits(emitter, wants, world, toSimulation);
            }
            emitter.WantsToEmitCount = wants;
        }
        // with no emitter that can take them they go, not saved up for a burst later
        if (!sent && _emitters.Count > 0)
        {
            _emitNow = 0;
            _emitAt.Clear();
        }

        for (int i = 0; i < _modules.Count; i++)
        {
            var component = _modules[i];
            var module = component.SimModule;
            if (module == null)
                continue;
            if (component.IsDestroyed)
            {
                _bindingsDirty = true;
                continue;
            }
            module.Enabled = component.Enabled && component.Slot?.IsActive == true;
            if (module.Enabled)
                component.PushParameters(module);
        }
    }

    // Emit and EmitAt with emitter components come out of the first one that can, EmitAt with that emitter's own turn
    // the step's own particles for it wait for the next step like the built in disc - xlinka
    private int WithCalledEmits(ParticleSimEmitter emitter, int wants, bool world, in float4x4 toSimulation)
    {
        if (_emitAt.Count > 0 && emitter is TransformableSimEmitter placed)
        {
            var (point, count) = _emitAt.Dequeue();
            var at = world ? toSimulation.MultiplyPoint(point) : Slot.GlobalPointToLocal(point);
            placed.Transform = float4x4.Translate(at - placed.Transform.MultiplyPoint(float3.Zero)) * placed.Transform;
            _emitNow = System.Math.Min(_emitNow + wants, MaxParticlesPerSystem);
            return count;
        }
        int now = _emitNow;
        _emitNow = 0;
        return System.Math.Min(wants + now, MaxParticlesPerSystem);
    }

    // count particles now from the emitter, on this machine only, whether or not it is emitting
    [SyncMethod]
    public void Emit(int count)
    {
        if (count > 0)
            _emitNow = System.Math.Min(_emitNow + count, MaxParticlesPerSystem);
    }

    // count particles now from a point in the world, on this machine only
    [SyncMethod]
    public void EmitAt(float3 position, int count)
    {
        if (count > 0 && float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z) && _emitAt.Count < 64)
            _emitAt.Enqueue((position, System.Math.Min(count, MaxParticlesPerSystem)));
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, RenderingLocale.ParticlesRow, $"{ParticleCount} / {Capacity}");
        InspectorStats.AddRow(ui, RenderingLocale.EmittersRow, _builtinEmitter != null ? RenderingLocale.BuiltInDisc : _emitters.Count.ToString());
        InspectorStats.AddRow(ui, RenderingLocale.ModulesRow, RenderingLocale.ModulesValue(_modules.Count, ModuleCount));
        InspectorStats.AddRow(ui, "ParticleSystem.Inspector.Renderers".AsLocale("Renderers"),
            _renderers.Count > 0 ? _renderers.Count.ToString() : "ParticleSystem.Inspector.BuiltInDraw".AsLocale("built-in"));
        InspectorStats.AddRow(ui, RenderingLocale.StepRow, FixedTimeStep.Value > 0f
            ? RenderingLocale.StepFixed((FixedTimeStep.Value * 1000f).ToString("0.#"))
            : RenderingLocale.StepVariable);
        InspectorStats.AddRow(ui, RenderingLocale.ThreadingRow, MultiThreaded.Value ? RenderingLocale.ThreadingParallel : RenderingLocale.ThreadingInline);
        InspectorStats.AddRow(ui, "ParticleSystem.Inspector.Space".AsLocale("Space"), IsWorldSpace
            ? "ParticleSystem.Inspector.SpaceWorld".AsLocale("world, particles stay where they are born")
            : "ParticleSystem.Inspector.SpaceSystem".AsLocale("particles ride this slot"));
        InspectorStats.AddRow(ui, RenderingLocale.RotationRow, _rotationSim != null ? RenderingLocale.RotationIntegrated
            : _hasRotationOutput ? RenderingLocale.RotationAtBirth : RenderingLocale.RotationOff);
        if (_trails != null)
            InspectorStats.AddRow(ui, RenderingLocale.TrailsRow, RenderingLocale.Strands(_trails.Output.StrandCount, _trails.Output.PointCount));
        if (_ribbons != null)
            InspectorStats.AddRow(ui, RenderingLocale.RibbonsRow, RenderingLocale.Strands(_ribbons.Output.StrandCount, _ribbons.Output.PointCount));
        if (_flipbook != null)
            InspectorStats.AddRow(ui, RenderingLocale.FlipbookRow, RenderingLocale.FlipbookValue(FlipbookColumns, FlipbookRows, FlipbookFrameCount));
        if (_lights != null)
            InspectorStats.AddRow(ui, RenderingLocale.LightCandidatesRow, $"{_lights.CandidateCount} / {_lights.MaxLights}");
    }
}
