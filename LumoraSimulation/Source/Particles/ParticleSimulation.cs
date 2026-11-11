// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

public sealed class ParticleSimulation : IDisposable
{
    // chunk size for per-particle passes, also the parallel dispatch granularity
    public const int ParticlesPerChunk = 2048;

    private const int DefaultMaxParticles = 1024;

    private readonly ParticleStartingData _starting = new();
    private readonly ParticleStateData _state = new();
    private readonly ParticleRenderData _render = new();

    private readonly List<ParticleSimModule> _modules = new();
    private readonly List<ParticleSimModule> _ordered = new();
    private readonly List<ParticleSimModule> _initOrdered = new();
    private readonly List<ParticleSimEmitter> _emitters = new();
    private readonly List<ParticleSimulation> _subEmissionTargets = new();

    private readonly List<IncomingBatch> _incoming = new();
    private readonly List<IncomingBatch> _incomingScratch = new();
    private readonly object _incomingLock = new();
    private int _incomingQueued;

    private int[] _dying = new int[128];
    private int _dyingCount;
    private ParticleMove[] _moves = new ParticleMove[128];
    private int _moveCount;
    private int[] _emitCounts = System.Array.Empty<int>();

    private readonly Action<int> _chunkJob;
    private int _jobCount;
    private float _jobDelta;
    private int _jobChunk = ParticlesPerChunk;

    // Adapt chunk size to measured per-particle cost so expensive systems parallelize sooner. Disjoint particle state makes chunk boundaries irrelevant to results. - xlinka
    public const int MinParticlesPerChunk = 256;
    private static readonly long ChunkTargetTicks = System.Diagnostics.Stopwatch.Frequency / 10000;
    private int _chunkSize = ParticlesPerChunk;
    private double _ticksPerParticle;
    private long _passTicks;

    private bool _moduleOrderDirty = true;
    private bool _chunksParallelSafe = true;
    private float _fixedStepAccumulator;
    private int _insertionCounter;
    private int _seed;

    // 1 while a thread is inside Update, and 1 once Dispose has started. see the gate note on Dispose
    private int _stepping;
    private int _disposing;

    private readonly struct IncomingBatch
    {
        public readonly SubEmissionBatch Batch;
        public readonly SubEmissionManager Owner;

        public IncomingBatch(SubEmissionBatch batch, SubEmissionManager owner)
        {
            Batch = batch;
            Owner = owner;
        }
    }

    public ParticleSimulation(int seed = 0)
    {
        _seed = seed;
        Random = new SeededRandom(seed);
        SubEmission = new SubEmissionManager(this);
        _chunkJob = RunChunkJob;
    }

    public int ParticleCount { get; private set; }

    // hard ceiling, emission stops at it. lowering it below the live count trims immediately
    public int MaxParticleCount { get; set; } = DefaultMaxParticles;

    public int FreeCapacity => System.Math.Max(0, MaxParticleCount - ParticleCount);

    // seconds simulated since the last reset
    public float Time { get; private set; }

    // seconds, 0 runs one variable step per update
    // a fixed step makes the result frame rate independent, so peers on the same seed actually match
    public float FixedTimeStep { get; set; }

    // cap on fixed sub-steps per update so a hitch can't spiral into a freeze
    public int MaxSubSteps { get; set; } = 4;

    private float4x4 _globalTransform = float4x4.Identity;
    private float4x4 _worldToSimulation = float4x4.Identity;
    private float _simulationScale = 1f;

    // simulation space to world, sub-emission, collisions and trails laid in world go through it. the owner sets it
    // before a step, never during one -xlinka
    public float4x4 GlobalTransform
    {
        get => _globalTransform;
        set
        {
            if (value == _globalTransform)
                return;
            _globalTransform = value;
            _worldToSimulation = value.Inverse;
            float scale = MathF.Cbrt(MathF.Abs(value.Determinant));
            _simulationScale = float.IsFinite(scale) ? scale : 1f;
        }
    }

    // cached inverse of GlobalTransform
    public float4x4 WorldToSimulation => _worldToSimulation;

    // metres per simulation unit, cube root of GlobalTransform's volume scale
    public float SimulationScale => _simulationScale;

    // measure live particle bounds every step into BoundsMin/BoundsMax. off unless something reads them
    public bool TrackBounds { get; set; }

    // valid after a step with TrackBounds on and at least one particle
    // simulation space, grown by the largest size component of any particle
    public bool HasBounds { get; private set; }
    public float3 BoundsMin { get; private set; }
    public float3 BoundsMax { get; private set; }

    private ChunkBounds[] _chunkBounds = new ChunkBounds[1];
    private int _boundsChunks;
    private bool _measureStep = true;

    private struct ChunkBounds
    {
        public float3 Min;
        public float3 Max;
        public float Size;
        public bool Any;
    }

    // deterministic source for everything decided at birth, reseeding replays the same effect
    public SeededRandom Random { get; private set; }

    public SubEmissionManager SubEmission { get; }

    // inline by default, assign a parallel scheduler to fan chunks across the thread pool
    public IParticleJobScheduler JobScheduler { get; set; } = InlineJobScheduler.Instance;

    // below this many particles it stays inline whatever the scheduler, or below two chunks once its chunks have been
    // cut finer for heavy modules
    public int ParallelThreshold { get; set; } = ParticlesPerChunk * 2;

    public bool IsDisposed { get; private set; }

    public int ModuleCount => _modules.Count;

    public int EmitterCount => _emitters.Count;

    // bumped once per completed step
    public int RenderVersion => _render.Version;

    public ParticleRenderData RenderData => _render;

    // shared columns, modules slice these, the core owns their lifetime
    public Span<float3> StartingPositions => _starting.Positions.AsSpan();
    public Span<floatQ> StartingRotations => _starting.Rotations.AsSpan();
    public Span<float3> StartingDirections => _starting.Directions.AsSpan();
    public Span<colorHDR> StartingColors => _starting.Colors.AsSpan();
    public Span<float3> StartingSizes => _starting.Sizes.AsSpan();
    public Span<float> StartingLifetimes => _starting.Lifetimes.AsSpan();
    public Span<uint> StartingSeeds => _starting.Seeds.AsSpan();
    public Span<float> CurrentLifetimes => _state.Lifetimes.AsSpan();
    public Span<float> NormalizedProgressions => _state.NormalizedProgression.AsSpan();
    public Span<float3> RenderPositions => _render.Positions.AsSpan();
    public Span<floatQ> RenderRotations => _render.Rotations.AsSpan();
    public Span<float3> RenderSizes => _render.Sizes.AsSpan();
    public Span<colorHDR> RenderColors => _render.Colors.AsSpan();

    // after the module set is rebuilt, so a host can refresh cached lookups
    public event Action? ModulesUpdated;

    // MODULES AND EMITTERS

    public T AddModule<T>() where T : ParticleSimModule, new()
    {
        var module = new T();
        AddModule(module);
        return module;
    }

    public void AddModule(ParticleSimModule module)
    {
        module.Attach(this);
        module.InsertionIndex = _insertionCounter++;
        _modules.Add(module);
        if (ParticleCount > 0)
            module.BackfillExistingParticles(ParticleCount);
        MarkModuleOrderDirty();
    }

    public void RemoveModule(ParticleSimModule module)
    {
        if (module.Simulation != this)
            throw new InvalidOperationException("Module does not belong to this simulation");
        _modules.Remove(module);
        _ordered.Remove(module);
        _initOrdered.Remove(module);
        module.Dispose();
        MarkModuleOrderDirty();
    }

    public T AddEmitter<T>() where T : ParticleSimEmitter, new()
    {
        var emitter = new T();
        AddEmitter(emitter);
        return emitter;
    }

    public void AddEmitter(ParticleSimEmitter emitter)
    {
        emitter.Attach(this);
        _emitters.Add(emitter);
    }

    public void RemoveEmitter(ParticleSimEmitter emitter)
    {
        if (!_emitters.Remove(emitter))
            throw new InvalidOperationException("Emitter does not belong to this simulation");
        emitter.Dispose();
    }

    public ParticleSimModule GetModule(int index) => _modules[index];

    public ParticleSimEmitter GetEmitter(int index) => _emitters[index];

    public T? TryGetModule<T>() where T : ParticleSimModule
    {
        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i] is T typed && typed.IsActive)
                return typed;
        }
        return null;
    }

    public void MarkModuleOrderDirty() => _moduleOrderDirty = true;

    private void EnsureModuleOrder()
    {
        if (!_moduleOrderDirty)
            return;
        _moduleOrderDirty = false;

        _ordered.Clear();
        _ordered.AddRange(_modules);
        _ordered.Sort(CompareModules);

        // single-instance modules, first in pipeline order wins and the rest go inactive
        // two integrators would each move the particle a full step
        var singletons = new HashSet<Type>();
        for (int i = 0; i < _ordered.Count; i++)
        {
            var module = _ordered[i];
            bool active = module.Enabled && (module.AllowMultipleInstances || singletons.Add(module.GetType()));
            module.SetActive(active);
        }

        // record per module which of its read columns are already written this frame, so appearance modules chain
        // instead of clobber
        var produced = ParticleRenderChannel.None;
        _chunksParallelSafe = true;
        for (int i = 0; i < _ordered.Count; i++)
        {
            var module = _ordered[i];
            if (!module.IsActive)
                continue;
            module.ReadsFromStarting = module.Consumes & ~produced;
            produced |= module.Produces;
            if (!module.SupportsParallelChunks)
                _chunksParallelSafe = false;
        }

        // stable on purpose, List.Sort isnt past 16 entries, cheers .NET, and the newborn pass order is what makes a
        // velocity initializer then a speed initializer mean v x speed not v -xlinka
        _initOrdered.Clear();
        for (int i = 0; i < _ordered.Count; i++)
        {
            var module = _ordered[i];
            if (!module.IsActive)
                continue;
            int at = _initOrdered.Count;
            while (at > 0 && _initOrdered[at - 1].InitPriority > module.InitPriority)
                at--;
            _initOrdered.Insert(at, module);
        }

        _subEmissionTargets.Clear();
        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].CollectSubEmissionTargets(_subEmissionTargets);
        }
        SubEmission.SetTargets(_subEmissionTargets);

        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].ModulesUpdated();
        }
        ModulesUpdated?.Invoke();
    }

    private static int CompareModules(ParticleSimModule a, ParticleSimModule b)
    {
        int phase = ((int)a.Phase).CompareTo((int)b.Phase);
        if (phase != 0)
            return phase;
        int order = a.OrderOffset.CompareTo(b.OrderOffset);
        return order != 0 ? order : a.InsertionIndex.CompareTo(b.InsertionIndex);
    }

    // STATE

    // same seed, same effect, on every peer
    public void Reseed(int seed)
    {
        _seed = seed;
        Random.Reseed(seed);
    }

    public int Seed => _seed;

    public void Clear()
    {
        EnsureModuleOrder();
        // trails a clear leaves fading still belong to the frame a queued rebase was taking them to
        if (_rebasePending)
        {
            _rebasePending = false;
            ApplyRebase(in _pendingRebase);
        }
        if (ParticleCount > 0)
            TrimParticles(0);
        Time = 0f;
        _fixedStepAccumulator = 0f;
    }

    // SIMULATION

    // gate against a Dispose mid-step and two threads stepping one system, a host batch holding it twice
    // both turn up as a bastard index off the end of an array from a thread with no useful stack -xlinka
    public void Update(float deltaTime)
    {
        if (IsDisposed || Volatile.Read(ref _disposing) != 0)
            return;

        if (Interlocked.CompareExchange(ref _stepping, 1, 0) != 0)
            return;
        try
        {
            if (Volatile.Read(ref _disposing) != 0)
                return;
            // before anything reads a position, even on an update that runs no step, since the transform it belongs
            // with is already set
            if (_rebasePending)
            {
                _rebasePending = false;
                ApplyRebase(in _pendingRebase);
            }
            if (!(deltaTime > 0f))
                return;

            float fixedStep = FixedTimeStep;
            if (fixedStep <= 0f)
            {
                _measureStep = true;
                Step(deltaTime);
                return;
            }

            _fixedStepAccumulator += deltaTime;
            int steps = 0;
            int maxSteps = System.Math.Max(1, MaxSubSteps);
            while (_fixedStepAccumulator >= fixedStep && steps < maxSteps && Volatile.Read(ref _disposing) == 0)
            {
                // the loops own test one step on, only the updates last sub-step measures bounds
                _measureStep = !(_fixedStepAccumulator - fixedStep >= fixedStep && steps + 1 < maxSteps);
                Step(fixedStep);
                _fixedStepAccumulator -= fixedStep;
                steps++;
            }
            // drop the remainder, a machine that can't keep up would fall further behind every frame at full sub-step cost
            if (steps >= maxSteps)
                _fixedStepAccumulator = 0f;
            // owners ask once per update, so an update with no step keeps its asks for the next one. dropped, a
            // 144 Hz frame against a 1/90 step lost 3 asks in 8 -xlinka
            if (steps == 0)
                CarryEmission();
        }
        finally
        {
            Volatile.Write(ref _stepping, 0);
        }
    }

    private void Step(float deltaTime)
    {
        Time += deltaTime;
        EnsureModuleOrder();

        if (ParticleCount > MaxParticleCount)
            TrimParticles(MaxParticleCount);

        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].PrepareUpdate(deltaTime);
        }

        UpdateLifetimes(deltaTime);
        EmitNewParticles();

        _boundsChunks = 0;
        if (ParticleCount > 0)
            SimulateModules(deltaTime);
        if (_measureStep || !TrackBounds)
            MergeBounds();

        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].PostprocessUpdate(deltaTime);
        }

        SubEmission.SubmitAll();
        _render.Version++;
    }

    private void SimulateModules(float deltaTime)
    {
        int count = ParticleCount;
        var scheduler = JobScheduler;
        int chunk = _chunkSize;
        bool parallel = scheduler != null
            && _chunksParallelSafe
            && !ReferenceEquals(scheduler, InlineJobScheduler.Instance)
            && count >= System.Math.Min(ParallelThreshold, chunk * 2);

        _passTicks = 0;
        if (!parallel)
        {
            _boundsChunks = 1;
            _jobChunk = System.Math.Max(count, 1);
            RunChunk(0, count, deltaTime);
            Retune(count);
            return;
        }

        // chunk bounds in fields, delegate built once, a closure here allocates every bloody step even on the inline path -xlinka
        _jobCount = count;
        _jobDelta = deltaTime;
        _jobChunk = chunk;
        int chunks = (count + chunk - 1) / chunk;
        if (TrackBounds && _chunkBounds.Length < chunks)
            _chunkBounds = new ChunkBounds[chunks];
        _boundsChunks = chunks;
        scheduler!.Schedule(_chunkJob, chunks);
        Retune(count);
    }

    // the chunk size for the next pass, a power of two from what a particle cost across this one's chunks
    private void Retune(int count)
    {
        if (count < MinParticlesPerChunk)
            return;
        double perParticle = Volatile.Read(ref _passTicks) / (double)count;
        _ticksPerParticle = _ticksPerParticle <= 0 ? perParticle : _ticksPerParticle * 0.8 + perParticle * 0.2;
        int size = ParticlesPerChunk;
        while (size > MinParticlesPerChunk && size * _ticksPerParticle > ChunkTargetTicks)
            size >>= 1;
        _chunkSize = size;
    }

    private void RunChunkJob(int index)
    {
        int offset = index * _jobChunk;
        RunChunk(offset, System.Math.Min(_jobChunk, _jobCount - offset), _jobDelta);
    }

    private void RunChunk(int offset, int count, float deltaTime)
    {
        if (count <= 0)
            return;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < _ordered.Count; i++)
        {
            var module = _ordered[i];
            if (module.IsActive)
                module.SimulateChunk(offset, count, deltaTime);
        }
        // in the chunk's own pass while its positions are still in cache, and on its own thread when parallel
        if (TrackBounds && _measureStep)
            MeasureChunk(offset, count);
        Interlocked.Add(ref _passTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started);
    }

    // comparisons not MathF.Min or vector min, those carry one NaN particle into the whole fucking box. measured as
    // fast as either, about 2 to 3 ns a particle
    private void MeasureChunk(int offset, int count)
    {
        var positions = _render.Positions.Slice(offset, count);
        var sizes = _render.Sizes.Slice(offset, count);
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, minZ = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity, maxZ = float.NegativeInfinity;
        float size = 0f;
        for (int i = 0; i < positions.Length; i++)
        {
            var p = positions[i];
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.y > maxY) maxY = p.y;
            if (p.z < minZ) minZ = p.z;
            if (p.z > maxZ) maxZ = p.z;
            var s = sizes[i];
            float a = MathF.Abs(s.x), b = MathF.Abs(s.y), c = MathF.Abs(s.z);
            if (a > size) size = a;
            if (b > size) size = b;
            if (c > size) size = c;
        }
        _chunkBounds[offset / _jobChunk] = new ChunkBounds
        {
            Min = new float3(minX, minY, minZ),
            Max = new float3(maxX, maxY, maxZ),
            Size = size,
            Any = minX <= maxX && minY <= maxY && minZ <= maxZ,
        };
    }

    private void MergeBounds()
    {
        if (!TrackBounds || _boundsChunks == 0 || ParticleCount == 0)
        {
            HasBounds = false;
            return;
        }
        bool any = false;
        var min = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        float size = 0f;
        for (int i = 0; i < _boundsChunks; i++)
        {
            ref var chunk = ref _chunkBounds[i];
            if (!chunk.Any)
                continue;
            any = true;
            min = new float3(MathF.Min(min.x, chunk.Min.x), MathF.Min(min.y, chunk.Min.y), MathF.Min(min.z, chunk.Min.z));
            max = new float3(MathF.Max(max.x, chunk.Max.x), MathF.Max(max.y, chunk.Max.y), MathF.Max(max.z, chunk.Max.z));
            if (chunk.Size > size)
                size = chunk.Size;
        }
        HasBounds = any && float.IsFinite(min.x + min.y + min.z + max.x + max.y + max.z + size);
        if (!HasBounds)
            return;
        var pad = new float3(size, size, size);
        BoundsMin = min - pad;
        BoundsMax = max + pad;
    }

    private bool _rebasePending;
    private float4x4 _pendingRebase = float4x4.Identity;

    // moves live particles from the old sim space into a new one without moving them in the world. change maps an
    // old-space point to the new space
    // runs now, between steps, the owner sets GlobalTransform to match right after -xlinka
    public void Rebase(in float4x4 change)
    {
        if (IsDisposed)
            return;
        var spin = new SpinWait();
        while (Interlocked.CompareExchange(ref _stepping, 1, 0) != 0)
            spin.SpinOnce();
        try
        {
            if (_rebasePending)
            {
                _rebasePending = false;
                ApplyRebase(in _pendingRebase);
            }
            ApplyRebase(in change);
        }
        finally
        {
            Volatile.Write(ref _stepping, 0);
        }
    }

    // same as Rebase but applied by the next Update on whatever thread steps it, so rescaling systems rebase in
    // parallel, not one by one on the world thread. two queued before an update compose -xlinka
    public void QueueRebase(in float4x4 change)
    {
        if (IsDisposed)
            return;
        _pendingRebase = _rebasePending ? change * _pendingRebase : change;
        _rebasePending = true;
    }

    private void ApplyRebase(in float4x4 change)
    {
        var rebase = new ParticleRebase(change);
        int count = ParticleCount;
        rebase.Points(_starting.Positions.Slice(0, count));
        rebase.Vectors(_starting.Directions.Slice(0, count));
        rebase.Rotations(_starting.Rotations.Slice(0, count));
        rebase.Points(_render.Positions.Slice(0, count));
        rebase.Rotations(_render.Rotations.Slice(0, count));
        // every module, live or not, an orphaned trail fading out has points and no particle
        for (int i = 0; i < _modules.Count; i++)
            _modules[i].RebaseParticles(in rebase);
        if (!HasBounds)
            return;
        // all eight corners, a turned box isnt spanned by its two turned extremes
        var lo = BoundsMin;
        var hi = BoundsMax;
        var min = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int corner = 0; corner < 8; corner++)
        {
            var p = rebase.Point(new float3((corner & 1) != 0 ? hi.x : lo.x, (corner & 2) != 0 ? hi.y : lo.y, (corner & 4) != 0 ? hi.z : lo.z));
            min = new float3(MathF.Min(min.x, p.x), MathF.Min(min.y, p.y), MathF.Min(min.z, p.z));
            max = new float3(MathF.Max(max.x, p.x), MathF.Max(max.y, p.y), MathF.Max(max.z, p.z));
        }
        BoundsMin = min;
        BoundsMax = max;
    }

    private void UpdateLifetimes(float deltaTime)
    {
        int count = ParticleCount;
        if (count == 0)
            return;

        var inverted = _starting.InvertedLifetimes.Slice(0, count);
        var remaining = _state.Lifetimes.Slice(0, count);
        var progression = _state.NormalizedProgression.Slice(0, count);

        _dyingCount = 0;
        for (int i = 0; i < count; i++)
        {
            float left = remaining[i] - deltaTime;
            remaining[i] = left;
            progression[i] = 1f - left * inverted[i];
            if (left < 0f || float.IsNaN(left))
                AddDying(i);
        }
        if (_dyingCount > 0)
            CompactDead();
    }

    private void AddDying(int index)
    {
        if (_dyingCount == _dying.Length)
            System.Array.Resize(ref _dying, _dying.Length * 2);
        _dying[_dyingCount++] = index;
    }

    // death sub-emitters read the dying indices before the plan replays, while still valid
    private void CompactDead()
    {
        int count = ParticleCount;
        int alive = count - _dyingCount;
        var dying = _dying.AsSpan(0, _dyingCount);

        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].ParticlesDying(dying);
        }

        if (_moves.Length < _dyingCount)
            System.Array.Resize(ref _moves, System.Math.Max(_moves.Length * 2, _dyingCount));
        _moveCount = 0;

        int tail = _dyingCount - 1;
        int src = count - 1;
        for (int i = 0; i < _dyingCount; i++)
        {
            int hole = dying[i];
            if (hole >= alive)
                break;
            while (tail >= 0 && src >= 0 && dying[tail] == src)
            {
                tail--;
                src--;
            }
            if (src < alive)
                break;
            _moves[_moveCount++] = new ParticleMove(hole, src);
            src--;
        }

        var moves = _moves.AsSpan(0, _moveCount);
        _starting.ApplyCompaction(moves, alive);
        _state.ApplyCompaction(moves, alive);
        _render.ApplyCompaction(moves, alive);
        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].ParticlesRemoved(moves, alive);
        }
        ParticleCount = alive;
        _dyingCount = 0;
    }

    private void TrimParticles(int newCount)
    {
        for (int i = 0; i < _ordered.Count; i++)
        {
            if (_ordered[i].IsActive)
                _ordered[i].TrimParticles(newCount);
        }
        _starting.TrimParticles(newCount);
        _state.TrimParticles(newCount);
        _render.TrimParticles(newCount);
        ParticleCount = newCount;
    }

    // EMISSION

    // a target that stops stepping, switched off or out of view, keeps no more than one full system of waiting
    // particles
    // unbounded, a parent at 6000/s filled 30k in 5 s and a fresh batch got allocated every step -xlinka
    internal void SubmitSubEmission(SubEmissionBatch batch, SubEmissionManager owner)
    {
        lock (_incomingLock)
        {
            if (!IsDisposed && Volatile.Read(ref _disposing) == 0 && _incomingQueued + batch.Count <= MaxParticleCount)
            {
                _incoming.Add(new IncomingBatch(batch, owner));
                _incomingQueued += batch.Count;
                return;
            }
        }
        owner.Return(batch);
    }

    private void CarryEmission()
    {
        for (int i = 0; i < _emitters.Count; i++)
        {
            var emitter = _emitters[i];
            emitter.Carried = System.Math.Min(MaxParticleCount, emitter.Carried + System.Math.Max(0, emitter.WantsToEmitCount));
            emitter.WantsToEmitCount = 0;
        }
    }

    // asks are consumed here, so the sub-steps of one fixed-step update emit them once, not once each
    private void EmitNewParticles()
    {
        int free = FreeCapacity;
        int emitterCount = _emitters.Count;

        if (_emitCounts.Length < emitterCount)
            _emitCounts = new int[System.Math.Max(emitterCount, 8)];
        int wanted = 0;
        for (int i = 0; i < emitterCount; i++)
        {
            var emitter = _emitters[i];
            int want = System.Math.Max(0, emitter.WantsToEmitCount) + emitter.Carried;
            emitter.WantsToEmitCount = 0;
            emitter.Carried = 0;
            _emitCounts[i] = want;
            wanted += want;
        }

        // count and drain from one snapshot. with separate locks a batch from a parent on another thread could land
        // in between, go uncounted and get dropped, about a fifth of a lifetime sub-emitter's output
        _incomingScratch.Clear();
        lock (_incomingLock)
        {
            _incomingScratch.AddRange(_incoming);
            _incoming.Clear();
            _incomingQueued = 0;
        }
        int incomingCount = 0;
        for (int i = 0; i < _incomingScratch.Count; i++)
            incomingCount += _incomingScratch[i].Batch.Count;
        wanted += incomingCount;

        if (wanted == 0 || free == 0)
        {
            DrainIncoming(0);
            return;
        }

        float scale = System.Math.Min(1f, free / (float)wanted);

        int budget = free;
        int planned = 0;
        for (int i = 0; i < emitterCount; i++)
        {
            int want = _emitCounts[i];
            int allowed = System.Math.Min(budget, (int)MathF.Round(want * scale));
            _emitCounts[i] = allowed;
            budget -= allowed;
            planned += allowed;
        }
        int incomingBudget = System.Math.Min(budget, (int)MathF.Round(incomingCount * scale));

        int firstNew = ParticleCount;
        int written = 0;
        if (planned > 0)
            written += RunEmitters(emitterCount);
        written += DrainIncoming(incomingBudget);

        if (written == 0)
            return;

        FinishNewParticles(firstNew, written);
    }

    private int RunEmitters(int emitterCount)
    {
        int written = 0;
        for (int i = 0; i < emitterCount; i++)
        {
            int request = _emitCounts[i];
            if (request <= 0)
                continue;

            int at = ParticleCount;
            IncreaseCount(request);

            var positions = _starting.Positions.Slice(at, request);
            var rotations = _starting.Rotations.Slice(at, request);
            var directions = _starting.Directions.Slice(at, request);
            var colors = _starting.Colors.Slice(at, request);
            var sizes = _starting.Sizes.Slice(at, request);
            var lifetimes = _starting.Lifetimes.Slice(at, request);

            var emitter = _emitters[i];
            int produced = emitter.Emit(request, positions, rotations, directions, colors, sizes, lifetimes);
            produced = System.Math.Clamp(produced, 0, request);

            if (produced < request)
            {
                TrimCountOnly(at + produced);
                if (produced == 0)
                    continue;
                positions = positions.Slice(0, produced);
                rotations = rotations.Slice(0, produced);
                directions = directions.Slice(0, produced);
                colors = colors.Slice(0, produced);
                sizes = sizes.Slice(0, produced);
                lifetimes = lifetimes.Slice(0, produced);
            }

            if (!emitter.InitializesRotations)
                rotations.Fill(floatQ.Identity);
            if (!emitter.InitializesDirections)
                directions.Fill(float3.Zero);
            if (!emitter.InitializesColors)
                colors.Fill(colorHDR.White);
            if (!emitter.InitializesSizes)
                sizes.Fill(float3.One);
            if (!emitter.InitializesLifetimes)
                lifetimes.Fill(1f);

            FillSeeds(at, produced);
            ParticleCount = at + produced;
            written += produced;
        }
        return written;
    }

    // drains the snapshot EmitNewParticles took, whatever is over budget goes back to its owner
    private int DrainIncoming(int budget)
    {
        if (_incomingScratch.Count == 0)
            return 0;

        int written = 0;
        var toLocal = _worldToSimulation;
        for (int b = 0; b < _incomingScratch.Count; b++)
        {
            var incoming = _incomingScratch[b];
            var batch = incoming.Batch;
            int take = System.Math.Min(batch.Count, budget - written);
            if (take > 0)
            {
                var rebase = toLocal * batch.SourceTransform;
                // inherited facings and sizes are in parent space too, placeholders like identity and one are left alone
                var turn = floatQ.Identity;
                float grow = 1f;
                if (batch.RotationInherited || batch.SizeInherited)
                {
                    rebase.Decompose(out _, out turn, out _);
                    grow = MathF.Cbrt(MathF.Abs(rebase.Determinant));
                    if (!float.IsFinite(grow) || grow <= 0f)
                        grow = 1f;
                }
                bool turnRotations = batch.RotationInherited;
                bool growSizes = batch.SizeInherited && MathF.Abs(grow - 1f) > 1e-6f;
                int at = ParticleCount;
                IncreaseCount(take);

                var positions = _starting.Positions.Slice(at, take);
                var rotations = _starting.Rotations.Slice(at, take);
                var directions = _starting.Directions.Slice(at, take);
                var colors = _starting.Colors.Slice(at, take);
                var sizes = _starting.Sizes.Slice(at, take);
                var lifetimes = _starting.Lifetimes.Slice(at, take);
                var source = batch.Particles;

                for (int i = 0; i < take; i++)
                {
                    positions[i] = rebase.MultiplyPoint(source[i].Position);
                    rotations[i] = turnRotations ? (turn * source[i].Rotation).Normalized : source[i].Rotation;
                    directions[i] = rebase.MultiplyVector(source[i].Direction);
                    colors[i] = source[i].Color;
                    sizes[i] = growSizes ? source[i].Size * grow : source[i].Size;
                    lifetimes[i] = source[i].Lifetime;
                }
                FillSeeds(at, take);
                ParticleCount = at + take;
                written += take;
            }
            incoming.Owner.Return(batch);
        }
        _incomingScratch.Clear();
        return written;
    }

    private void FillSeeds(int index, int count)
    {
        var seeds = _starting.Seeds.Slice(index, count);
        for (int i = 0; i < count; i++)
            seeds[i] = Random.NextUInt();
    }

    // first newborn pass runs BEFORE lifetime state and render columns are seeded, seeding reads the STARTING columns
    // the initializers scaled
    // nothing in the first pass reads render or state columns. dont shuffle it
    private void FinishNewParticles(int index, int count)
    {
        for (int i = 0; i < _initOrdered.Count; i++)
            _initOrdered[i].InitializeNewParticles(index, count);

        var lifetimes = _starting.Lifetimes.Slice(index, count);
        var inverted = _starting.InvertedLifetimes.Slice(index, count);
        var remaining = _state.Lifetimes.Slice(index, count);
        var progression = _state.NormalizedProgression.Slice(index, count);

        for (int i = 0; i < count; i++)
        {
            float life = lifetimes[i];
            if (!(life > 1e-5f))
            {
                life = 1e-5f;
                lifetimes[i] = life;
            }
            inverted[i] = 1f / life;
            remaining[i] = life;
            progression[i] = 0f;
        }

        _starting.Positions.Slice(index, count).CopyTo(_render.Positions.Slice(index, count));
        _starting.Rotations.Slice(index, count).CopyTo(_render.Rotations.Slice(index, count));
        _starting.Sizes.Slice(index, count).CopyTo(_render.Sizes.Slice(index, count));
        _starting.Colors.Slice(index, count).CopyTo(_render.Colors.Slice(index, count));

        for (int i = 0; i < _initOrdered.Count; i++)
            _initOrdered[i].NewParticlesInitialized(index, count);
    }

    private void IncreaseCount(int newParticles)
    {
        _starting.IncreaseCount(newParticles);
        _state.IncreaseCount(newParticles);
        _render.IncreaseCount(newParticles);
    }

    private void TrimCountOnly(int newCount)
    {
        _starting.TrimParticles(newCount);
        _state.TrimParticles(newCount);
        _render.TrimParticles(newCount);
    }

    // waits out a step in flight before freeing. no deadlock, only caller is OnDestroy on the world thread and
    // Parallel.For doesnt return until every iteration has, so the spinning thread never holds the gate -xlinka
    public void Dispose()
    {
        if (IsDisposed || Interlocked.Exchange(ref _disposing, 1) != 0)
            return;

        var spin = new SpinWait();
        while (Volatile.Read(ref _stepping) != 0)
            spin.SpinOnce();

        IsDisposed = true;
        for (int i = 0; i < _modules.Count; i++)
            _modules[i].Dispose();
        _modules.Clear();
        _ordered.Clear();
        _initOrdered.Clear();
        for (int i = 0; i < _emitters.Count; i++)
            _emitters[i].Dispose();
        _emitters.Clear();
    }
}
