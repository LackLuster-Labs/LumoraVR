// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Core.Physics;
using Lumora.Simulation;
using Lumora.Simulation.SoftBody;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Physics")]
[DefaultUpdateOrder(-4000)]
public class SquishyBody : Component, IInputUpdateReceiver, ISoftBodySpace, ISoftBodyCollisionHandler, IMeshSourceReader, ICustomInspectorUI
{
    [Group("General")]
    public readonly SyncRef<Component> SourceMesh;

    public readonly Sync<SimulationDevice> SimulationDevice;

    // empty = the source renderers own materials
    public readonly AssetRef<MaterialAsset> Material;

    // 0..1, exponent-corrected per iteration so the same setting is the same stiffness at 4 or 16 iterations
    [Group("Dynamics")]
    public readonly Sync<float> Stiffness;

    // resistance to folding 0..1, 0 = folds like wet paper, ~0.1-0.3 = fabric that holds a drape, higher = stiff sheet
    public readonly Sync<float> BendStiffness;

    // fraction of velocity lost per 1/60 s at any refresh rate, 0 = bouncy, higher = sluggish
    public readonly Sync<float> Damping;

    // 0..1, 1 = full stick on contact, lower keeps tangential sliding so cloth slips down slopes and doesn't glue
    public readonly Sync<float> Friction;

    // air velocity, applied per triangle by its facing so edge-on catches nothing and face-on everything, flags and
    // capes billow not slide
    // a still sheet face-on accelerates at its length in m/s^2, cloth already moving with the air isnt pushed further
    [Group("Wind")]
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float3> Wind;

    // 0 = perfectly steady wind, ~0.5 = natural gusting
    public readonly Sync<float> WindGustiness;

    // more = stiffer/stabler
    [Group("Simulation")]
    public readonly Sync<int> Iterations;

    // 0 = floppy cloth, positive = holds a balloon
    public readonly Sync<float> Pressure;

    // shape retention 0..1, each frame pulls particles toward rest shape. bounded pull, no runaway
    // 0 = floppy cloth, ~0.2 = wobbly jelly, ~0.6 = firm bouncy ball -xlinka
    public readonly Sync<float> ShapeRetention;

    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float3> Gravity;

    // pins every rest vertex with local Y above this, +Inf pins none
    [Group("Pinning")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PinAboveLocalY;

    [Group("Collision")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ParticleRadius;

    public readonly SyncRefList<ISpringCollider> Colliders;

    // world Y, NaN disables
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> GroundY;

    // drapes over any world geometry, not just the assigned dynamic-bone colliders, costs a raycast per moving
    // particle per frame
    // also what lets it meet other soft bodies and push back on rigid bodies this machine simulates
    public readonly Sync<bool> CollideWithWorld;

    // kilograms spread evenly over the particles. only contacts read it, impulse into a rigid body it lands on and
    // how two soft bodies share a push
    // gravity moves every mass alike
    [Quantity(typeof(MassKind))]
    public readonly Sync<float> Mass;

    // metres from the local head, same as the renderers visibility range. 0 never pauses
    // LOD costs solve accuracy not look, the solver corrects stiffness for iteration count -xlinka
    [Group("Simulation")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance;

    public readonly Sync<int> MaxParticles;

    [Group("Skin")]
    public readonly Sync<SoftBodySkinMode> SkinMode;

    // while following, fraction of the way back to the posed skin each free vertex gets pulled per step
    // 0 hangs like cloth, ~0.3 keeps the pose and jiggles around it, 1 sits on the skin
    public readonly Sync<float> SkinFollow;

    // only vertices weighted to these bones or below move, the skinned mesh keeps drawing the rest
    // empty = whole mesh moves, held by what the top-most bones carry
    public readonly SyncRefList<Slot> SimulateBones;

    // simulating user, holder, else wearer or seated user, else the host
    // the host sets it, everyone elses copy is moved onto what it streams
    [Group("Simulation")]
    [NonPersistent]
    [DontCopy]
    public readonly SyncRef<User> SimulatingUser;

    // last resting shape, kept by the host for late joiners
    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly SyncArray<byte> RestState;

    private readonly SoftBodyNetwork _net;
    private double _netMs;

    private readonly SoftBodySolver _solver = new();
    private float3[]? _uploadedLocal; // last local positions actually pushed to the mesh, for the rest skip check
    private readonly List<Slot> _selfExclude = new();
    private readonly List<Slot> _overlapScratch = new(); // broadphase, anything near the body this frame
    private DeformableMesh? _deformed;
    private MeshRenderer? _deformedRenderer;
    private bool _registered;
    private bool _built;

    // anchor is the slot the bent mesh draws in, the bodys own child or the deformable meshs slot when bending in place
    private Slot? _anchorSlot;
    private bool _bendsSource;
    private SoftBodyMeshMap? _map;
    private SkinnedPose? _skin;
    private bool _follows;
    private int[] _skinVertices = Array.Empty<int>();    // mesh vertex behind every body vertex
    private float[] _freedom = Array.Empty<float>();     // per body vertex, 0 held on the skin, 1 free
    private float[] _particleFreedom = Array.Empty<float>();
    private bool[]? _skinTriangles;                      // source triangles drawn here instead, null = all of them
    private int _skinTriangleCount;
    private string _heldBy = "";
    private SkinnedMeshRenderer? _hiddenSkin;
    private MeshRenderer? _hiddenRenderer;
    private string? _status;
    private bool _buildQueued;
    private bool _building;
    private int _builtBaseVersion = -1;
    private readonly MeshSourceWatch _watch;
    private double _lastStepMs;

    // per-frame working arrays, sized at build
    private float3[] _particleLocal = Array.Empty<float3>();
    private float3[] _particleReference = Array.Empty<float3>();
    private float3[] _vertexReference = Array.Empty<float3>();
    private float3[] _vertexOut = Array.Empty<float3>();
    private float3[] _poseWorld = Array.Empty<float3>();
    private float3[] _poseNormalWorld = Array.Empty<float3>();
    private float4[]? _poseTangentWorld;
    private float3[] _referenceNormals = Array.Empty<float3>();
    private float4[]? _referenceTangents;
    private float3[] _goalWorld = Array.Empty<float3>();
    private float3[] _lastGoal = Array.Empty<float3>();
    private bool _poseSampled;

    // sleep, a settled body stops simulating and stops re-uploading its mesh which is the expensive bit
    // wakes only when its own slot or one of its colliders moves. a room of resting cloth costs almost nothing -xlinka
    private bool _perturbedThisFrame;
    private float3 _lastSlotPos;
    private floatQ _lastSlotRot = floatQ.Identity;
    private float3[]? _lastColliderPos;
    private bool _worldNear;                              // broadphase, a world collider overlaps the body this frame
    private readonly List<Slot> _nearSlots = new();       // world colliders currently near, to detect one intruding
    private readonly List<float3> _nearPos = new();
    private readonly List<floatQ> _nearRot = new();
    private float3 _boundsCentre;                         // body AABB this frame, from the collider snapshot
    private float3 _boundsSize;
    private SoftBodyBudget? _budget;
    private World? _budgetWorld;

    // queued on the worlds soft body batch, constraint half on the pool against the anchor frozen here, contact half
    // on the world thread
    private readonly FrozenAnchor _anchor = new();
    private int _batchSteps;
    private float _batchSub;
    private double _batchNow;

    public SquishyBody()
    {
        SourceMesh = new SyncRef<Component>(this);
        SimulationDevice = new Sync<SimulationDevice>(this, Lumora.Simulation.SimulationDevice.Automatic);
        Material = new AssetRef<MaterialAsset>(this);
        Stiffness = new Sync<float>(this, 0.6f);
        BendStiffness = new Sync<float>(this, 0.15f);
        Damping = new Sync<float>(this, 0.02f);
        Friction = new Sync<float>(this, 1f);
        Wind = new Sync<float3>(this, float3.Zero);
        WindGustiness = new Sync<float>(this, 0.5f);
        Iterations = new Sync<int>(this, 8);
        Pressure = new Sync<float>(this, 0f);
        ShapeRetention = new Sync<float>(this, 0f);
        Gravity = new Sync<float3>(this, new float3(0f, -9.81f, 0f));
        PinAboveLocalY = new Sync<float>(this, float.PositiveInfinity);
        ParticleRadius = new Sync<float>(this, 0.02f);
        Colliders = new SyncRefList<ISpringCollider>(this);
        GroundY = new Sync<float>(this, float.NaN);
        CollideWithWorld = new Sync<bool>(this, false);
        Mass = new Sync<float>(this, 1f);
        MaxViewDistance = new Sync<float>(this, 0f);
        MaxParticles = new Sync<int>(this, DefaultMaxParticles);
        SkinMode = new Sync<SoftBodySkinMode>(this, SoftBodySkinMode.FollowPose);
        SkinFollow = new Sync<float>(this, 0.3f);
        SimulateBones = new SyncRefList<Slot>(this);
        SimulatingUser = new SyncRef<User>(this);
        RestState = new SyncArray<byte>();
        _net = new SoftBodyNetwork(this);
        _watch = new MeshSourceWatch(() =>
        {
            if (!IsDestroyed && !_built)
                RequestBuild();
        });
    }

    // enough for hand-built cloth or jelly, small enough that a dense import costs about 1 ms
    public const int DefaultMaxParticles = 2048;

    private const int HardMaxParticles = 16384;

    public override void OnAwake()
    {
        base.OnAwake();
        SourceMesh.OnChanged += _ => RequestBuild();
        SkinMode.OnChanged += _ => RequestBuild();
        MaxParticles.OnChanged += _ => RequestBuild();
        PinAboveLocalY.OnChanged += _ => RequestBuild();
        SimulateBones.OnChanged += _ => RequestBuild();
        SkinFollow.OnChanged += _ => UpdatePulls();
        ShapeRetention.OnChanged += _ => UpdatePulls();

        // a settled body only wakes on a move, so tuning edits wake it too or gravity switched on in the inspector
        // leaves a jelly hanging in the bloody air -xlinka
        Gravity.OnChanged += _ => _tuned = true;
        Pressure.OnChanged += _ => _tuned = true;
        ShapeRetention.OnChanged += _ => _tuned = true;
        Stiffness.OnChanged += _ => _tuned = true;
        BendStiffness.OnChanged += _ => _tuned = true;
        Damping.OnChanged += _ => _tuned = true;
        Friction.OnChanged += _ => _tuned = true;
        Iterations.OnChanged += _ => _tuned = true;
        ParticleRadius.OnChanged += _ => _tuned = true;
        GroundY.OnChanged += _ => _tuned = true;
        CollideWithWorld.OnChanged += _ => _tuned = true;
        Mass.OnChanged += _ => _tuned = true;
        SimulationDevice.OnChanged += _ => _tuned = true;

        SimulatingUser.MarkHostOnly();
        RestState.MarkHostOnly();
        RestState.ArrayChanged += _ => _net.RecordChanged();
    }

    private bool _tuned;

    public override void OnStart()
    {
        base.OnStart();
        var input = Engine.Current?.InputInterface;
        if (input != null)
        {
            input.RegisterInputEventReceiver(this);
            _registered = true;
        }
        RequestBuild();
    }

    public override void OnDestroy()
    {
        _solver.ReleaseCompute();
        if (_registered)
            Engine.Current?.InputInterface?.UnregisterInputEventReceiver(this);
        if (World != null)
            SoftBodyStepBatch.For(World).Remove(this);
        _watch.Watch(null);
        WatchDeformable(null);
        ApplyRendererHiding(false);
        ReleaseHiddenSources();
        // a copy drawn beside a renderer elsewhere isn't under this slot and would outlive the body
        if (_ownSlot != null && !_ownSlot.IsDestroyed && !ReferenceEquals(_ownSlot.Parent, Slot)
            && World != null && !World.IsDisposed && World.State == World.WorldState.Running)
            _ownSlot.Destroy();
        base.OnDestroy();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        ApplyRendererHiding(_built);
    }

    public override void OnDisabled()
    {
        _solver.ReleaseCompute();
        base.OnDisabled();
        ApplyRendererHiding(false);
    }

    // human-readable state, or why it isn't running
    public string? Status => _status;

    public int ParticleCount => _solver.ParticleCount;

    public int PinnedCount => _solver.PinnedCount;

    public bool IsBuilt => _built;

    public bool FollowsPose => _follows;

    public DeformableMesh? Deformed => _deformed;

    public SoftBodyMeshMap? ParticleMap => _map;

    public double LastStepMilliseconds => _lastStepMs;

    // ONE SHEET ON SCREEN
    // while simulating, renderers on this slot drawing SourceMesh are hidden or the undeformed sheet shows
    // local to each machine, the renderer flag is never replicated
    private void ApplyRendererHiding(bool simulating)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || _bendsSource)
            return;
        var source = SourceMesh.Target;
        var mesh = MeshSource.MeshOf(source);
        bool drawnHere = false;
        foreach (var renderer in slot.GetComponents<MeshRenderer>())
        {
            if (renderer.IsDestroyed)
                continue;
            if (mesh != null && ReferenceEquals(renderer.Mesh.Target, mesh))
                drawnHere = true;
            renderer.SetLocallyHiddenMesh(simulating ? mesh : null);
        }

        if (source is MeshRenderer || source is SkinnedMeshRenderer)
            drawnHere = true;
        if (simulating && _built)
        {
            if (source is MeshRenderer sourceRenderer && !sourceRenderer.IsDestroyed && !ReferenceEquals(sourceRenderer.Slot, slot))
            {
                if (!ReferenceEquals(_hiddenRenderer, sourceRenderer))
                    ShowRenderer();
                sourceRenderer.SetLocallyHiddenMesh(mesh);
                _hiddenRenderer = sourceRenderer;
            }
            if (source is SkinnedMeshRenderer skinned && !skinned.IsDestroyed && _skin != null)
            {
                if (!ReferenceEquals(_hiddenSkin, skinned))
                    ShowSkin();
                skinned.SetLocalHide(this, _skinTriangles == null, _skinTriangles);
                _hiddenSkin = skinned;
            }
        }
        else
        {
            ShowRenderer();
            ShowSkin();
        }

        if (_deformedRenderer != null && !_deformedRenderer.IsDestroyed)
            _deformedRenderer.SetLocallyHiddenMesh(!simulating && drawnHere ? _deformed : null);
    }

    private void ShowRenderer()
    {
        if (_hiddenRenderer != null && !_hiddenRenderer.IsDestroyed)
            _hiddenRenderer.SetLocallyHiddenMesh(null);
        _hiddenRenderer = null;
    }

    private void ShowSkin()
    {
        if (_hiddenSkin != null && !_hiddenSkin.IsDestroyed)
            _hiddenSkin.ClearLocalHide(this);
        _hiddenSkin = null;
    }

    private void ReleaseHiddenSources()
    {
        var source = SourceMesh.Target;
        if (_hiddenRenderer != null && (!ReferenceEquals(_hiddenRenderer, source) || IsDestroyed))
            ShowRenderer();
        if (_hiddenSkin != null && (!ReferenceEquals(_hiddenSkin, source) || IsDestroyed || _skin == null))
            ShowSkin();
    }

    public void BeforeInputUpdate() { }

    public void AfterInputUpdate()
    {
        // inactive slot isnt drawn so dont solve it either or hidden cloth still costs full price. it holds and
        // resumes from there -xlinka
        if (!Enabled || IsDestroyed || Slot?.IsActive != true)
        {
            _solver.ResetVelocities();
            return;
        }
        // skin-following bodies step in the late update, after the bones moved
        if (!_built || _follows)
            return;

        // not while IsLoading, that covers PendingHookCreations so the landing colliders might not exist yet
        // stepping in that window drops the cloth through to the floor, great. hold the authored pose -xlinka
        if (HeldByLoad())
        {
            _solver.ResetVelocities();
            return;
        }

        if (IsBeyondViewDistance())
        {
            _paused = true;
            return;
        }
        if (_paused)
        {
            // anchor might have moved so restart from the rest shape not the parked pose, see
            // SoftBodySolver.ResetToRest
            _paused = false;
            _solver.ResetToRest(this);
            _uploadedLocal = null;
            InvalidateContacts();
            _net.Restarted();
        }

        bool told = NetworkBeforeStep();
        SnapshotColliders();
        _perturbedThisFrame = CheckPerturbed() || told;
        var world = World;
        // at rest and undisturbed, skip sim and mesh upload but still report position to the worlds batch
        // so a soft body stepping nearby meets it, see SoftBodyStepBatch
        if (!_solver.IsAwake && !_perturbedThisFrame)
        {
            if (world != null && TouchesSoftBodies)
                SoftBodyStepBatch.For(world).NoteResting(this, world.Time.UpdateIndex);
            if (_redraw)
            {
                _redraw = false;
                WriteBack();
            }
            _net.WhileAsleep();
            return;
        }
        _solver.Wake();
        PrepareStep();
        if (world != null)
        {
            SoftBodyStepBatch.For(world).Enqueue(this, world.Time.UpdateIndex);
            return;
        }

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0, steps = _batchSteps; i < steps; i++)
        {
            SolveBatchedStep(i);
            ResolveBatchedStep(i);
        }
        FinishBatchedStep((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
    }

    // sets this frame's parameters, iterations, substeps and the frozen anchor for the pool half
    private void PrepareStep()
    {
        PushSolverParameters();
        var budget = Budget();
        _solver.Iterations = _solver.WantsCompute ? IterationsForDistance() : ScaleIterations(IterationsForDistance(), budget);
        _queryMargin = MathF.Max(_solver.AverageEdgeLength * 2f, MathF.Max(ParticleRadius.Value, 0f));

        // clamped delta, never one big step. SmoothDelta averages raw frame time with no ceiling so one world-load
        // hitch holds it near 0.2 s and a particle steps further than the box is thick, ffs
        // substepping stops tunnelling -xlinka
        var world = World;
        float dt = world?.Time.Delta ?? (1f / 60f);
        int steps = (int)MathF.Ceiling(dt / MaxSubstep);
        if (steps < 1)
            steps = 1;
        else if (steps > MaxSubsteps)
            steps = MaxSubsteps;
        _batchSteps = steps;
        _batchSub = MathF.Min(dt / steps, MaxSubstep);
        _batchNow = WindClock(world);
        bool carried = _net.CarryFrame(out var carry);
        _anchor.Capture(AnchorSlot, carried, carry);
        MarkGivingBodies();
    }

    // SOFT AGAINST SOFT, WORLD SIDE.
    internal bool TouchesSoftBodies => _built && !_follows && CollideWithWorld.Value && _solver.IsBuilt;

    internal SoftBodySolver Solver => _solver;

    internal float3 FrameBoundsCentre => _boundsCentre;

    internal float3 FrameBoundsSize => _boundsSize;

    // frame this body last stepped because a neighbour pulled it in
    internal ulong RestCheckedFrame;

    // steps without waking, so particles keep sleep counts and it drops out once nothing moves it
    internal bool JoinStep()
    {
        if (IsDestroyed || !TouchesSoftBodies || !Enabled || Slot?.IsActive != true || _batchSteps > 0)
            return false;
        PrepareStep();
        return true;
    }

    private SoftBodyBudget? Budget()
    {
        if (!ReferenceEquals(_budgetWorld, World))
        {
            _budgetWorld = World;
            _budget = SoftBodyBudget.For(World);
        }
        return _budget;
    }

    internal int BatchedSteps => _batchSteps;

    // pool thread, arithmetic half of one substep. touches only the solver and the frozen anchor
    internal void SolveBatchedStep(int substep)
    {
        if (substep < _batchSteps)
            _solver.SolveConstraints(_batchSub, _batchNow, _anchor);
    }

    // world thread, after every body solved the same substep. world contacts, ground, sleep
    internal void ResolveBatchedStep(int substep)
    {
        if (substep >= _batchSteps || IsDestroyed)
            return;
        _stepIndex++;
        _solver.ResolveContacts(this, this);
    }

    internal void FinishBatchedStep(double milliseconds)
    {
        _batchSteps = 0;
        if (IsDestroyed)
            return;
        ApplyPushes();
        // the slot first, the mesh is drawn in its space
        NetworkAfterStep();
        WriteBack();
        _lastStepMs = milliseconds + _netMs;
        _budget?.Report(World?.Time.UpdateIndex ?? 0UL, _lastStepMs);
        _netMs = 0.0;
    }

    // THE NETWORK. what it costs counts as the body's own step
    private bool NetworkBeforeStep()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        bool told = _net.BeforeStep(World?.Time.Delta ?? (1f / 60f));
        _netMs = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return told;
    }

    private void NetworkAfterStep()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        _net.AfterStep();
        _netMs += (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    internal Slot Anchor => AnchorSlot;

    // FREE BODIES CARRY THEIR SLOT
    // no pins, no skin, drawn on its own slot, so the slot goes where the body is and a collider and a grabbable on
    // it stay with the body. only the machine running it writes it. held, the hand has it instead
    // pinned and skinned bodies hang off their slot like normal -xlinka
    internal bool CarriesSlot => _built && _skin == null && _solver.PinnedCount == 0 && ReferenceEquals(AnchorSlot, Slot) && !_net.Carried;

    private bool _redraw;

    internal void PlaceSlot(in float3 position, in floatQ rotation)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || slot.LocalPosition.IsDriven || slot.LocalRotation.IsDriven)
            return;
        slot.SetSimulatedPose(position, rotation);
        _lastSlotPos = slot.GlobalPosition;
        _lastSlotRot = slot.GlobalRotation;
    }

    private void MoveWithSlot(in float3 fromPos, in floatQ fromRot, in float3 toPos, in floatQ toRot)
    {
        var turn = (toRot * fromRot.Inverse).Normalized;
        _solver.MoveRigid(fromPos, turn, toPos - fromPos);
        _net.Jumped(turn);
        _uploadedLocal = null;
        InvalidateContacts();
    }

    // gusts on the session clock so every machine blows the same gusts at once, pinned cloth in wind isn't streamed
    // wrapped hourly so a float still holds the phase finely -xlinka
    private static double WindClock(World? world)
        => world == null ? 0.0 : world.SessionClock.SessionSeconds % 3600.0;

    // the posed skin under every particle this frame, while following one
    internal float3[]? Goals => _follows ? _goalWorld : null;

    internal void RestorePulls()
    {
        if (_skin != null)
            UpdatePulls();
        else
            _solver.SetPull(null);
    }

    // slot matrices get snapshotted before the worker step since workers cant read slots
    // the held transform is relative to the pickup hand
    private sealed class FrozenAnchor : ISoftBodySpace
    {
        private float4x4 _toWorld = float4x4.Identity;
        private float4x4 _toLocal = float4x4.Identity;

        public void Capture(Slot slot, bool carried, in float4x4 carry)
        {
            _toWorld = carried ? slot.LocalToWorld * carry : slot.LocalToWorld;
            _toLocal = carried ? _toWorld.Inverse : slot.WorldToLocal;
        }

        public float3 LocalPointToGlobal(in float3 local) => _toWorld.MultiplyPoint(in local);

        public float3 GlobalPointToLocal(in float3 global) => _toLocal.MultiplyPoint(in global);
    }

    private const float MaxSubstep = 1f / 60f;
    private const int MaxSubsteps = 2;

    private static int ScaleIterations(int iterations, SoftBodyBudget? budget)
    {
        if (budget == null || budget.IterationScale >= 1f)
            return iterations;
        return System.Math.Max(1, (int)MathF.Round(iterations * budget.IterationScale));
    }

    // FOLLOWING A SKIN
    // late update, alone, off the batch, bones settle after IK and the result has to land before this frames hooks
    // out of range or loading it still rides the pose unsimulated so the part never freezes in the air -xlinka
    public override void OnLateUpdate(float delta)
    {
        if (!_follows || !_built || IsDestroyed || _skin == null || _map == null)
            return;
        if (!Enabled || Slot?.IsActive != true)
        {
            _solver.ResetVelocities();
            return;
        }

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        bool moved = _skin.Refresh() || !_poseSampled;
        if (moved)
            SamplePose();

        if (HeldByLoad() || IsBeyondViewDistance())
        {
            _paused = true;
            _solver.ResetVelocities();
            if (moved)
                WriteFollowing(rigid: true);
            return;
        }

        bool jumped = false;
        if (moved || _paused)
        {
            _solver.SetGoals(_goalWorld);
            jumped = GoalsJumped();
        }
        if (_paused || jumped)
        {
            _paused = false;
            _solver.ResetToRest(this);
            _uploadedLocal = null;
            InvalidateContacts();
            _net.Restarted();
        }

        bool told = NetworkBeforeStep();
        SnapshotColliders();
        _perturbedThisFrame = CheckPerturbed() || moved || told;
        if (!_solver.IsAwake && !_perturbedThisFrame)
        {
            _net.WhileAsleep();
            return;
        }
        _solver.Wake();

        PushSolverParameters();
        _solver.Iterations = _solver.WantsCompute ? IterationsForDistance() : ScaleIterations(IterationsForDistance(), Budget());
        _queryMargin = MathF.Max(_solver.AverageEdgeLength * 2f, MathF.Max(ParticleRadius.Value, 0f));

        MarkGivingBodies();
        var world = World;
        float dt = world?.Time.Delta ?? (1f / 60f);
        int steps = System.Math.Clamp((int)MathF.Ceiling(dt / MaxSubstep), 1, MaxSubsteps);
        float sub = MathF.Min(dt / steps, MaxSubstep);
        double now = WindClock(world);
        for (int i = 0; i < steps; i++)
        {
            _solver.SolveConstraints(sub, now, this);
            _stepIndex++;
            _solver.ResolveContacts(this, this);
        }
        ApplyPushes();

        WriteFollowing(rigid: false);
        _net.AfterStep();
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _lastStepMs = ms;
        _budget?.Report(World?.Time.UpdateIndex ?? 0UL, ms);
        _netMs = 0.0;
    }

    // samples the posed skin under every body vertex, each particle's goal is the mean of its vertices
    private void SamplePose()
    {
        _skin!.Sample(_skinVertices, _poseWorld, _poseNormalWorld, _poseTangentWorld);
        _map!.Average(_poseWorld, _goalWorld);
        _poseSampled = true;
    }

    // a respawn or seat change moves the avatar further in one frame than a body can follow, restart from the pose,
    // don't fling it after
    private bool GoalsJumped()
    {
        bool jumped = false;
        if (_lastGoal.Length == _goalWorld.Length)
        {
            float limit = MathF.Max(1.5f, _solver.AverageEdgeLength * 40f);
            float limitSq = limit * limit;
            for (int i = 0; i < _goalWorld.Length; i++)
            {
                if (float3.DistanceSquared(_goalWorld[i], _lastGoal[i]) > limitSq)
                {
                    jumped = true;
                    break;
                }
            }
        }
        if (_lastGoal.Length != _goalWorld.Length)
            _lastGoal = new float3[_goalWorld.Length];
        Array.Copy(_goalWorld, _lastGoal, _goalWorld.Length);
        return jumped;
    }

    private void WriteFollowing(bool rigid)
    {
        var deformed = _deformed;
        var map = _map;
        var anchor = AnchorSlot;
        if (deformed == null || map == null || anchor == null || anchor.IsDestroyed)
            return;

        var toLocal = anchor.WorldToLocal;
        for (int v = 0; v < _vertexReference.Length; v++)
        {
            _vertexReference[v] = toLocal.MultiplyPoint(in _poseWorld[v]);
            var n = toLocal.MultiplyVector(in _poseNormalWorld[v]);
            float l = n.LengthSquared;
            _referenceNormals[v] = l > 1e-20f ? n / MathF.Sqrt(l) : float3.Up;
        }
        if (_poseTangentWorld != null && _referenceTangents != null)
        {
            for (int v = 0; v < _referenceTangents.Length; v++)
            {
                var t = _poseTangentWorld[v];
                var d = toLocal.MultiplyVector(new float3(t.x, t.y, t.z));
                float l = d.LengthSquared;
                d = l > 1e-20f ? d / MathF.Sqrt(l) : float3.Right;
                _referenceTangents[v] = new float4(d.x, d.y, d.z, t.w);
            }
        }

        if (rigid)
        {
            deformed.UpdatePositions(_vertexReference, _vertexReference, _referenceNormals, _referenceTangents);
            return;
        }

        for (int p = 0; p < _particleLocal.Length; p++)
        {
            _particleLocal[p] = toLocal.MultiplyPoint(_solver.GetPosition(p));
            _particleReference[p] = toLocal.MultiplyPoint(in _goalWorld[p]);
        }
        map.Displace(_particleLocal, _particleReference, _vertexReference, _vertexOut);
        deformed.UpdatePositions(_vertexOut, _vertexReference, _referenceNormals, _referenceTangents);
    }

    // DISTANCE GATING
    // iterations fall toward a quarter near MaxViewDistance, solver corrects stiffness for iteration count -xlinka

    private bool _paused;
    private Slot? _localHead;
    private double _nextHeadScan = double.NegativeInfinity;

    // simulate a bit past the distance, the renderer has its own fade band and a garment frozen inside it is visibly still
    private const float ViewDistanceFadeMargin = 3f;

    // seconds between local head lookups while missing. the body-node lookup allocates a predicate, no per-frame path
    // may make that garbage
    private const double HeadScanInterval = 1.0;

    private bool TryGetHeadDistance(out float distance)
    {
        distance = 0f;
        if (_localHead == null || _localHead.IsDestroyed)
        {
            _localHead = null;
            double now = World?.Time.TotalTime ?? 0d;
            if (now < _nextHeadScan)
                return false;
            _nextHeadScan = now + HeadScanInterval;

            var head = World?.LocalUser?.Root?.HeadSlot;
            if (head == null || head.IsDestroyed)
                return false;
            _localHead = head;
        }

        distance = (Slot.GlobalPosition - _localHead.GlobalPosition).Length;
        return true;
    }

    // the simulating machine doesn't pause for its own view while other users are here, it would stop for everyone
    private bool IsBeyondViewDistance()
    {
        if (_net.Runs && _net.Watched)
            return false;
        float max = MaxViewDistance.Value;
        if (max <= 0f || !TryGetHeadDistance(out float distance))
            return false;

        // tighter to come back than to leave, so a body on the line doesn't pause and reseed every other frame
        float cutoff = (max + ViewDistanceFadeMargin) * (_paused ? 0.95f : 1f);
        return distance > cutoff;
    }

    private int IterationsForDistance()
    {
        int full = System.Math.Clamp(Iterations.Value, 1, 32);
        float max = MaxViewDistance.Value;
        if (max <= 0f || !TryGetHeadDistance(out float distance))
            return full;

        float near = max * 0.35f;
        if (distance <= near)
            return full;

        int floor = System.Math.Max(1, full / 4);
        float t = System.Math.Clamp((distance - near) / MathF.Max(max - near, 1e-3f), 0f, 1f);
        return System.Math.Max(floor, (int)MathF.Round(full + (floor - full) * t));
    }

    // true if anything that can move this body changed, its own slot since pinned particles ride it, or any assigned
    // colliders slot
    // cheap transform compares, returns on the first move so a sleeping body wakes the frame its touched -xlinka
    private bool CheckPerturbed()
    {
        bool moved = _tuned;
        _tuned = false;

        // wind is a continuous force, a windy body never rests, and a dormant one must wake as soon as wind is on,
        // nothing else in the wake model notices it
        if (Wind.Value.LengthSquared > 1e-8f)
            moved = true;

        var anchor = AnchorSlot;
        float3 pos = anchor.GlobalPosition;
        floatQ rot = anchor.GlobalRotation;
        float turned = _lastSlotRot.x * rot.x + _lastSlotRot.y * rot.y + _lastSlotRot.z * rot.z + _lastSlotRot.w * rot.w;
        if (float3.DistanceSquared(pos, _lastSlotPos) > 1e-8f || MathF.Abs(turned) < 0.99999f)
        {
            // a free body isnt held by its slot. the machine running it takes a move from outside like an edit or a
            // gizmo as the body moved with it
            // anywhere else the slot is only catching up with the body, a redraw -xlinka
            if (CarriesSlot)
            {
                _redraw = true;
                if (_net.Runs)
                {
                    MoveWithSlot(_lastSlotPos, _lastSlotRot, pos, rot);
                    moved = true;
                }
            }
            else
            {
                moved = true;
            }
        }
        _lastSlotPos = pos;
        _lastSlotRot = rot;

        // collider movement comes from this frame's snapshot, so a sleeping body pays one world-space resolve per
        // collider, not per collider per particle
        int count = _shapeCount;
        if (_lastColliderPos == null || _lastColliderPos.Length != count)
        {
            _lastColliderPos = new float3[count];
            moved = true;
        }
        for (int i = 0; i < count; i++)
        {
            float3 cp = _shapes[i].BoundsMin;
            if (float3.DistanceSquared(cp, _lastColliderPos[i]) > 1e-8f)
                moved = true;
            _lastColliderPos[i] = cp;
        }

        // asleep and undisturbed, overlap query every other frame, it isnt free and a wake one frame late is
        // invisible
        // awake, every frame, the contact cache below depends on what moved -xlinka
        if (CollideWithWorld.Value && World?.Physics != null)
        {
            bool probe = moved || _solver.IsAwake || ((World.Time?.UpdateIndex ?? 0UL) & 1UL) == 0UL;
            if (probe)
            {
                // grown by the contact margin, a bare edge sits on the resting surface which flips in and out of the
                // set, drops every cached contact and wakes the body, so the bloody thing never sleeps and creeps -xlinka
                float grow = 2f * MathF.Max(_solver.AverageEdgeLength * 2f, MathF.Max(ParticleRadius.Value, 0f));
                _worldNear = World.Physics.OverlapBox(_boundsCentre, _boundsSize + new float3(grow, grow, grow), floatQ.Identity, _overlapScratch) > 0;
                if (NearSetChangedOrMoved(out float displacement, out bool rotated))
                {
                    moved = true;
                    // translation can retain free-air cache as clearance debt but invalidates cached surfaces
                    // entering, leaving or rotation invalidates all contacts - xlinka
                    if (InvalidateNear())
                    {
                    }
                    else if (rotated || displacement < 0f)
                        InvalidateContacts();
                    else
                    {
                        _nearMotion += displacement;
                        _surfaceEpoch++;
                    }
                }
            }
        }
        else
        {
            _worldNear = false;
        }
        return moved;
    }

    // side effect, rebuilds the cached near-set. a membership change returns a negative displacement -xlinka
    private bool NearSetChangedOrMoved(out float displacement, out bool rotated)
    {
        displacement = 0f;
        rotated = false;
        _changed.Clear();
        bool membership = false;
        for (int i = 0; i < _overlapScratch.Count; i++)
        {
            var s = _overlapScratch[i];
            var at = s.GlobalPosition;
            int idx = _nearSlots.IndexOf(s);
            if (idx < 0)
            {
                membership = true;
                NoteChanged(at, at, s);
                continue;
            }
            float moved = float3.Distance(at, _nearPos[idx]);
            if (moved > 1e-4f)
                displacement = MathF.Max(displacement, moved);
            var rot = s.GlobalRotation;
            var was = _nearRot[idx];
            float dot = rot.x * was.x + rot.y * was.y + rot.z * was.z + rot.w * was.w;
            bool turned = MathF.Abs(dot) < 0.99999f;
            if (turned)
                rotated = true;
            if (turned || moved > 1e-4f)
                NoteChanged(_nearPos[idx], at, s);
        }
        for (int j = 0; j < _nearSlots.Count; j++)
        {
            if (_overlapScratch.Contains(_nearSlots[j]))
                continue;
            membership = true;
            NoteChanged(_nearPos[j], _nearPos[j], _nearSlots[j]);
        }
        _nearSlots.Clear();
        _nearPos.Clear();
        _nearRot.Clear();
        for (int i = 0; i < _overlapScratch.Count; i++)
        {
            var s = _overlapScratch[i];
            _nearSlots.Add(s);
            _nearPos.Add(s.GlobalPosition);
            _nearRot.Add(s.GlobalRotation);
        }
        if (membership)
        {
            displacement = -1f;
            return true;
        }
        return displacement > 0f || rotated;
    }

    // WHERE THE NEAR SET CHANGED
    // only contacts inside a changed members reach sphere re-query, unknown reach or too many changes drop the lot -xlinka
    private readonly List<float4> _changed = new();
    private const int MostChangedRegions = 24;

    private void NoteChanged(in float3 from, in float3 to, Slot slot)
    {
        if (_changed.Count > MostChangedRegions)
            return;
        float reach = ReachOf(slot);
        var mid = (from + to) * 0.5f;
        _changed.Add(new float4(mid.x, mid.y, mid.z, reach + float3.Distance(from, to) * 0.5f));
    }

    // reach of a slot's own solid colliders from its origin, world metres, infinity when it has none
    private static float ReachOf(Slot slot)
    {
        if (slot == null || slot.IsDestroyed)
            return float.PositiveInfinity;
        float reach = -1f;
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is not Collider { IsSolid: true } collider)
                continue;
            var bounds = collider.GetLocalBounds();
            if (bounds.IsEmpty)
                continue;
            var c = bounds.Center;
            var e = bounds.Extents;
            var far = new float3(MathF.Abs(c.x) + e.x, MathF.Abs(c.y) + e.y, MathF.Abs(c.z) + e.z);
            reach = MathF.Max(reach, far.Length);
        }
        if (reach < 0f)
            return float.PositiveInfinity;
        var scale = slot.GlobalScale;
        return reach * MathF.Max(MathF.Abs(scale.x), MathF.Max(MathF.Abs(scale.y), MathF.Abs(scale.z)));
    }

    private bool InvalidateNear()
    {
        int regions = _changed.Count;
        if (regions == 0 || regions > MostChangedRegions)
            return false;
        for (int r = 0; r < regions; r++)
        {
            if (!float.IsFinite(_changed[r].w))
                return false;
        }
        var contacts = _contacts;
        float pad = MathF.Max(ParticleRadius.Value, 0f) + _queryMargin;
        for (int i = 0; i < contacts.Length; i++)
        {
            ref var c = ref contacts[i];
            if (c.State == ContactNone)
                continue;
            float slack = pad + (c.State == ContactClear ? c.Clearance : 0f);
            var p = c.QueriedAt;
            for (int r = 0; r < regions; r++)
            {
                var sphere = _changed[r];
                float dx = p.x - sphere.x, dy = p.y - sphere.y, dz = p.z - sphere.z;
                float reach = sphere.w + slack;
                if (dx * dx + dy * dy + dz * dz < reach * reach)
                {
                    c.State = ContactNone;
                    break;
                }
            }
        }
        return true;
    }

    // BUILD
    // runs on the world thread outside any step

    private Slot AnchorSlot => _anchorSlot != null && !_anchorSlot.IsDestroyed ? _anchorSlot : Slot;

    private void RequestBuild()
    {
        if (_buildQueued || IsDestroyed || World == null)
            return;
        _buildQueued = true;
        World.RunSynchronously(() =>
        {
            _buildQueued = false;
            if (!IsDestroyed)
                Rebuild();
        });
    }

    private void Teardown()
    {
        _solver.ReleaseCompute();
        if (_built)
            ApplyRendererHiding(false);
        _built = false;
        _follows = false;
        _map = null;
        _skin = null;
        _skinTriangles = null;
        _poseSampled = false;
        _paused = false;
        _uploadedLocal = null;
        ReleaseHiddenSources();
    }

    private void Rebuild()
    {
        if (IsDestroyed || World == null || Slot == null)
            return;
        _building = true;
        try
        {
            Teardown();
            _status = null;
            var source = SourceMesh.Target;
            if (source == null)
            {
                WatchDeformable(null);
                _watch.Watch(null);
                return;
            }

            string? problem = MeshSource.Refusal(source, keepsRenderers: true);
            if (problem == null && IsOwnOutput(source))
                problem = "that is this body's own output";
            if (problem != null)
            {
                _status = $"not used: {problem}";
                WatchDeformable(null);
                _watch.Watch(null);
                return;
            }

            _watch.Watch(MeshSource.Provider(source));

            if (source is SkinnedMeshRenderer skinned)
            {
                BuildFromSkin(skinned);
                return;
            }

            DeformableMesh target;
            if (source is DeformableMesh plugged)
            {
                target = plugged;
                _bendsSource = true;
                _deformedRenderer = null;
                // a leftover child from bending a copy would leave a stale one beside it
                var own = Slot.FindChild("Deformed");
                own?.GetComponent<MeshRenderer>()?.SetLocallyHiddenMesh(own.GetComponent<DeformableMesh>());
            }
            else
            {
                _bendsSource = false;
                target = OwnDeformable(HomeOf(source));
                var mesh = MeshSource.MeshOf(source);
                target.ClearHandedGeometry();
                if (!ReferenceEquals(target.Mesh.Target, mesh))
                    target.Mesh.Target = mesh!;
            }
            UseDeformable(target);

            if (!target.HasBase)
            {
                _status = target.SourceProblem != null ? $"not used: {target.SourceProblem}" : "waiting for the mesh to load";
                return;
            }

            if (!BuildFromBase(target.BasePositions, target.BaseTriangles, null))
                return;
            ConfigureRenderer(source, null);
            _builtBaseVersion = target.BaseVersion;
            Finish();
        }
        finally
        {
            _building = false;
        }
    }

    // true when the source is this body's own output, using it would feed back
    public bool IsOwnOutput(Component source)
    {
        if (MeshSource.MeshOf(source) is not DeformableMesh mesh || mesh.Slot == null)
            return false;
        return ReferenceEquals(mesh, _deformed) && !_bendsSource
            || mesh.Slot.SlotName.Value == "Deformed" && ReferenceEquals(mesh.Slot.Parent, Slot);
    }

    // bent copy draws beside the renderer it replaces, so it shows where that renderer drew and moves with that
    // object
    // a bare mesh has no place of its own and draws on this body's slot
    private Slot HomeOf(Component source)
        => source is MeshRenderer renderer && renderer.Slot is { IsDestroyed: false } home ? home : Slot;

    private Slot? _ownSlot;

    private DeformableMesh OwnDeformable(Slot home)
    {
        // deformed result renders on a child slot, the source mesh is data only
        var deformedSlot = home.FindChildOrAdd("Deformed");
        // a copy this body drew somewhere else is destroyed on the move
        if (_ownSlot != null && !_ownSlot.IsDestroyed && !ReferenceEquals(_ownSlot, deformedSlot))
            _ownSlot.Destroy();
        _ownSlot = deformedSlot;
        return deformedSlot.GetComponent<DeformableMesh>() ?? deformedSlot.AttachComponent<DeformableMesh>();
    }

    private DeformableMesh? _watchedDeformable;

    private void UseDeformable(DeformableMesh target)
    {
        _deformed = target;
        _anchorSlot = _bendsSource ? target.Slot : target.Slot?.Parent ?? Slot;
        WatchDeformable(target);
    }

    private void WatchDeformable(DeformableMesh? target)
    {
        if (ReferenceEquals(target, _watchedDeformable))
            return;
        if (_watchedDeformable != null)
            _watchedDeformable.BaseChanged -= OnBaseChanged;
        _watchedDeformable = target;
        if (target != null)
            target.BaseChanged += OnBaseChanged;
    }

    // base changed under the body, mesh edited or loaded. a shape this body set itself is ignored
    private void OnBaseChanged(DeformableMesh deformable)
    {
        if (_building || IsDestroyed || _skin != null || deformable.BaseVersion == _builtBaseVersion)
            return;
        RequestBuild();
    }

    // builds particles, solver and working arrays from the shape in anchor space. hold is per vertex
    private bool BuildFromBase(float3[] positions, int[] triangles, float[]? vertexHold)
    {
        int cap = System.Math.Clamp(MaxParticles.Value <= 0 ? HardMaxParticles : MaxParticles.Value, 16, HardMaxParticles);
        var map = SoftBodyMeshMap.Build(positions, triangles, cap);
        if (map.ParticleCount == 0 || map.ParticleTriangles.Length == 0)
        {
            _status = "not used: the mesh has no triangles";
            return false;
        }
        _map = map;

        float[]? hold = null;
        if (vertexHold != null)
        {
            hold = new float[map.ParticleCount];
            map.Average(vertexHold, hold);
        }

        // the solver derives stretch edges, bend cross-edges, rest volume, shape-match offsets and the long-range
        // attachment map from topology
        // this only supplies geometry and the pin line
        PushSolverParameters();
        _solver.Build(map.ParticleRest, map.ParticleTriangles, PinAboveLocalY.Value, hold, this);

        int n = map.ParticleCount;
        _particleLocal = new float3[n];
        _particleReference = new float3[n];
        _vertexOut = new float3[map.VertexCount];
        _uploadedLocal = null; // force the first upload

        _lastColliderPos = null;
        _nearSlots.Clear();
        _nearPos.Clear();
        _nearRot.Clear();
        _contacts = new WorldContact[n];
        InvalidateContacts();
        var anchor = AnchorSlot;
        _lastSlotPos = anchor.GlobalPosition;
        _lastSlotRot = anchor.GlobalRotation;

        _selfExclude.Clear();
        _selfExclude.Add(Slot);
        if (!ReferenceEquals(anchor, Slot))
            _selfExclude.Add(anchor);
        return true;
    }

    // hold only while the world comes up or the body hasnt run yet, its collider might still be on its way
    // a running body carries on through a big spawn or a join elsewhere, which also queues platform nodes. holding
    // there freezes every bloody curtain in the room and drops its motion -xlinka
    private bool _ranOnce;

    private bool HeldByLoad()
    {
        var world = World;
        if (world == null || !world.IsLoading)
        {
            _ranOnce = _built;
            return false;
        }
        return !_ranOnce || world.IsSessionStartPending || world.State != World.WorldState.Running;
    }

    private void Finish()
    {
        _built = true;
        _ranOnce = false;
        _solver.ResetVelocities();
        _net.Bind();
        ApplyRendererHiding(Enabled.Value);
        if (_status == null)
            _status = Describe();
    }

    // THE SKIN
    private void BuildFromSkin(SkinnedMeshRenderer skinned)
    {
        var pose = SkinnedPose.TryCreate(skinned, out string? problem);
        if (pose == null)
        {
            _status = problem;
            // mesh arrives through the watch, a skeleton becomes usable with no notification
            if (problem != null && problem.StartsWith("waiting"))
                World!.RunInUpdates(30, () => { if (!IsDestroyed && !_built) RequestBuild(); });
            return;
        }

        var mesh = pose.Mesh;
        int vertexCount = mesh.VertexCount;
        var allVertices = new int[vertexCount];
        for (int v = 0; v < vertexCount; v++)
            allVertices[v] = v;

        // freedom per mesh vertex
        var freedom = new float[vertexCount];
        bool region = SimulateBones.Count > 0;
        if (region)
        {
            var roots = new List<Slot>();
            foreach (var bone in SimulateBones)
                if (bone != null && !bone.IsDestroyed)
                    roots.Add(bone);
            var free = pose.BonesUnder(roots);
            for (int v = 0; v < vertexCount; v++)
                freedom[v] = pose.WeightOn(v, free);
            _heldBy = "all but " + pose.BoneNames(free);
        }
        else if (pose.IsRigid)
        {
            for (int v = 0; v < vertexCount; v++)
                freedom[v] = 1f;
            _heldBy = "nothing, no bones";
        }
        else
        {
            var anchors = pose.AnchorBones(allVertices);
            for (int v = 0; v < vertexCount; v++)
                freedom[v] = 1f - pose.WeightOn(v, anchors);
            _heldBy = pose.BoneNames(anchors);
        }

        // triangles this body takes over, counted across triangle submeshes in order
        int triangleTotal = 0;
        foreach (var submesh in mesh.Submeshes)
            if (submesh != null && submesh.Topology == PhosTopology.Triangles)
                triangleTotal += submesh.IndexCount / 3;
        var taken = new bool[triangleTotal];
        var used = new int[vertexCount];
        Array.Fill(used, -1);
        var bodyVertices = new List<int>();
        var shapeSubmeshes = new List<(int source, List<int> indices)>();
        int takenCount = 0;
        int triangleBase = 0;
        for (int s = 0; s < mesh.Submeshes.Count; s++)
        {
            var submesh = mesh.Submeshes[s];
            if (submesh == null || submesh.Topology != PhosTopology.Triangles)
                continue;
            var raw = submesh.RawIndices;
            int triangles = submesh.IndexCount / 3;
            List<int>? kept = null;
            for (int t = 0; t < triangles; t++)
            {
                int a = raw[t * 3], b = raw[t * 3 + 1], c = raw[t * 3 + 2];
                if (region && freedom[a] <= 0.001f && freedom[b] <= 0.001f && freedom[c] <= 0.001f)
                    continue;
                taken[triangleBase + t] = true;
                takenCount++;
                kept ??= new List<int>();
                kept.Add(Take(a));
                kept.Add(Take(b));
                kept.Add(Take(c));
            }
            if (kept != null)
                shapeSubmeshes.Add((s, kept));
            triangleBase += triangles;
        }

        if (takenCount == 0)
        {
            _status = region
                ? "not used: nothing here is weighted to SimulateBones"
                : "not used: the skinned mesh has no triangles";
            return;
        }

        _skin = pose;
        _skinVertices = bodyVertices.ToArray();
        _skinTriangles = takenCount == triangleTotal ? null : taken;
        _skinTriangleCount = takenCount;
        pose.Use(_skinVertices);
        pose.Refresh();

        int n = _skinVertices.Length;
        _freedom = new float[n];
        for (int i = 0; i < n; i++)
            _freedom[i] = freedom[_skinVertices[i]];

        _poseWorld = new float3[n];
        _poseNormalWorld = new float3[n];
        _poseTangentWorld = mesh.HasTangents ? new float4[n] : null;
        _vertexReference = new float3[n];
        _referenceNormals = new float3[n];
        _referenceTangents = mesh.HasTangents ? new float4[n] : null;
        pose.Sample(_skinVertices, _poseWorld, _poseNormalWorld, _poseTangentWorld);

        _bendsSource = false;
        var target = OwnDeformable(Slot);
        UseDeformable(target);
        var anchor = AnchorSlot;
        var toLocal = anchor.WorldToLocal;
        var shape = new PhosMesh
        {
            HasNormals = true,
            HasTangents = mesh.HasTangents,
            HasColors = mesh.HasColors,
        };
        bool uv0 = mesh.HasUV0s, uv1 = mesh.HasUV1s;
        if (uv0)
            shape.SetHasUV(0, true);
        if (uv1)
            shape.SetHasUV(1, true);
        shape.IncreaseVertexCount(n);
        for (int i = 0; i < n; i++)
        {
            int v = _skinVertices[i];
            shape.RawPositions[i] = toLocal.MultiplyPoint(in _poseWorld[i]);
            var normal = toLocal.MultiplyVector(in _poseNormalWorld[i]);
            shape.RawNormals[i] = normal.LengthSquared > 1e-20f ? normal.Normalized : float3.Up;
            if (shape.HasTangents && _poseTangentWorld != null)
            {
                var t = _poseTangentWorld[i];
                var d = toLocal.MultiplyVector(new float3(t.x, t.y, t.z));
                d = d.LengthSquared > 1e-20f ? d.Normalized : float3.Right;
                shape.RawTangents[i] = new float4(d.x, d.y, d.z, t.w);
            }
            if (shape.HasColors)
                shape.RawColors[i] = mesh.RawColors[v];
            if (uv0)
                shape.RawUV0s[i] = mesh.RawUV0s[v];
            if (uv1)
                shape.RawUV1s[i] = mesh.RawUV1s[v];
        }
        var sourceSubmeshes = new List<int>();
        foreach (var (source, indices) in shapeSubmeshes)
        {
            var submesh = new PhosTriangleSubmesh(shape);
            shape.Submeshes.Add(submesh);
            for (int t = 0; t + 2 < indices.Count; t += 3)
                submesh.AddTriangle(indices[t], indices[t + 1], indices[t + 2]);
            sourceSubmeshes.Add(source);
        }

        if (target.Mesh.Target != null)
            target.Mesh.Target = null!;
        target.SetGeometry(shape);
        _builtBaseVersion = target.BaseVersion;

        _follows = SkinMode.Value == SoftBodySkinMode.FollowPose;
        var vertexHold = new float[n];
        for (int i = 0; i < n; i++)
            vertexHold[i] = HoldFor(_freedom[i]);
        if (!BuildFromBase(target.BasePositions, target.BaseTriangles, vertexHold))
        {
            _skin = null;
            return;
        }
        _particleFreedom = new float[_map!.ParticleCount];
        _map.Average(_freedom, _particleFreedom);
        _goalWorld = new float3[_map.ParticleCount];
        _lastGoal = Array.Empty<float3>();
        _map.Average(_poseWorld, _goalWorld);
        _poseSampled = true;
        if (_follows)
        {
            _solver.SetGoals(_goalWorld);
            GoalsJumped();
        }
        UpdatePulls();

        ConfigureRenderer(skinned, sourceSubmeshes);
        Finish();
        if (pose.UnresolvedBones > 0)
            _status += $"; {pose.UnresolvedBones} bones missing from the skeleton";

        int Take(int vertex)
        {
            if (used[vertex] < 0)
            {
                used[vertex] = bodyVertices.Count;
                bodyVertices.Add(vertex);
            }
            return used[vertex];
        }
    }

    // zero freedom is pinned. following means free vertices pulled onto the skin by SkinFollow, part-held ones more,
    // ShapeRetention on top since a followed bodys rest shape is the pose
    // baked means only part-held vertices pull back to the baked pose, shape matching stays its own
    private float HoldFor(float freedom)
    {
        if (freedom <= 0.001f)
            return 1f;
        float free = System.Math.Clamp(freedom, 0f, 1f);
        if (SkinMode.Value == SoftBodySkinMode.FollowPose)
        {
            float follow = 1f - free * (1f - System.Math.Clamp(SkinFollow.Value, 0f, 1f));
            float shape = System.Math.Clamp(ShapeRetention.Value, 0f, 1f);
            return System.Math.Min(1f - (1f - follow) * (1f - shape), 0.999f);
        }
        return System.Math.Min(1f - free, 0.999f);
    }

    private void UpdatePulls()
    {
        if (!_built || _skin == null || _map == null || _particleFreedom.Length != _map.ParticleCount)
            return;
        var pull = new float[_particleFreedom.Length];
        for (int p = 0; p < pull.Length; p++)
            pull[p] = _particleFreedom[p] <= 0.001f ? 0f : HoldFor(_particleFreedom[p]);
        _solver.SetPull(pull);
    }

    // child renderer draws the bent mesh. Material wins when set, else each surface uses the source's material for its submesh
    private void ConfigureRenderer(Component source, List<int>? skinSubmeshes)
    {
        if (_bendsSource || _deformed == null)
            return;
        var deformedSlot = _deformed.Slot;
        var renderer = deformedSlot.GetComponent<MeshRenderer>() ?? deformedSlot.AttachComponent<MeshRenderer>();
        // cloth is one thin layer so it casts shadows from both faces
        // the default shadow pass culls back faces so with a light on the far side the shadow lands on the wrong side
        // or just vanishes, cheers
        if (renderer.ShadowCastMode.Value != Components.ShadowCastMode.TwoSided)
            renderer.ShadowCastMode.Value = Components.ShadowCastMode.TwoSided;
        if (!ReferenceEquals(renderer.Mesh.Target, _deformed))
            renderer.Mesh.Target = _deformed;
        _deformedRenderer = renderer;

        if (Material.Target != null)
        {
            if (!ReferenceEquals(renderer.Material.Target, Material.Target))
                renderer.Material.Target = Material.Target;
            return;
        }

        // a bare mesh takes the materials of a renderer drawing it beside the body, or beside the mesh
        if (MeshSource.IsMesh(source))
            source = RendererDrawing(source, Slot) ?? RendererDrawing(source, source.Slot) ?? source;

        var wanted = new List<IAssetProvider<MaterialAsset>?>();
        if (source is SkinnedMeshRenderer skinned && skinSubmeshes != null)
        {
            foreach (int submesh in skinSubmeshes)
                wanted.Add(skinned.MaterialFor(submesh));
        }
        else if (source is MeshRenderer sourceRenderer)
        {
            // materials map by submesh on an asset mesh, by drawing surface on a procedural one
            var mesh = MeshSource.Geometry(sourceRenderer);
            bool bySubmesh = sourceRenderer.Mesh.Target is not ProceduralMesh;
            int surface = 0;
            if (mesh != null)
            {
                for (int s = 0; s < mesh.Submeshes.Count; s++)
                {
                    var submesh = mesh.Submeshes[s];
                    if (submesh is not PhosTriangleSubmesh || submesh.IndexCount < 3)
                        continue;
                    wanted.Add(sourceRenderer.SurfaceMaterialProvider(bySubmesh ? s : surface));
                    surface++;
                }
            }
        }
        if (wanted.Count == 0)
            return;

        bool same = renderer.Materials.Count == wanted.Count;
        for (int i = 0; same && i < wanted.Count; i++)
            same = ReferenceEquals(renderer.Materials[i], wanted[i]);
        if (same)
            return;
        while (renderer.Materials.Count > wanted.Count)
            renderer.Materials.RemoveAt(renderer.Materials.Count - 1);
        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < renderer.Materials.Count)
                renderer.Materials.GetElement(i).Target = wanted[i]!;
            else
                renderer.Materials.Add(wanted[i]!);
        }
    }

    private static MeshRenderer? RendererDrawing(Component mesh, Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return null;
        foreach (var renderer in slot.GetComponents<MeshRenderer>())
            if (!renderer.IsDestroyed && ReferenceEquals(renderer.Mesh.Target, mesh) && renderer.Materials.Count > 0)
                return renderer;
        return null;
    }

    // cheap enough to call every step
    private void PushSolverParameters()
    {
        _solver.Device = SimulationDevice.Value;
        _solver.Stiffness = Stiffness.Value;
        _solver.BendStiffness = BendStiffness.Value;
        _solver.Damping = Damping.Value;
        _solver.Friction = Friction.Value;
        _solver.Wind = Wind.Value;
        _solver.WindGustiness = WindGustiness.Value;
        _solver.Iterations = Iterations.Value;
        _solver.Pressure = Pressure.Value;
        _solver.ShapeRetention = ShapeRetention.Value;
        _solver.Gravity = Gravity.Value;
        _solver.ParticleRadius = ParticleRadius.Value;
        _solver.GroundY = GroundY.Value;
        float mass = Mass.Value;
        _solver.Mass = float.IsFinite(mass) && mass > 1e-3f ? mass : 1e-3f;
    }

    // solver anchor space is the slot the bent mesh draws in. pinned particles go through it every step, that's what
    // carries a grabbed body with its holder
    float3 ISoftBodySpace.LocalPointToGlobal(in float3 local) => AnchorSlot.LocalPointToGlobal(local);

    float3 ISoftBodySpace.GlobalPointToLocal(in float3 global) => AnchorSlot.GlobalPointToLocal(global);

    bool ISoftBodyCollisionHandler.ResolveParticle(int index, ref float3 position, float radius)
    {
        bool hit = false;
        _stepBody = null;

        if (_worldNear && CollideWithWorld.Value && World?.Physics != null
            && ResolveAgainstWorld(index, ref position, radius))
        {
            hit = true;
            _stepBody = _contacts.Length > index ? _contacts[index].Body : null;
        }

        var shapes = _shapes;
        for (int i = 0; i < _shapeCount; i++)
        {
            if (shapes[i].Resolve(ref position, radius))
            {
                hit = true;
                _stepBody = null;
            }
        }
        _stepParticle = index;
        return hit;
    }

    // PUSHING BACK
    // body read from the engine once, each push added to that copy, so pushes can't exceed what the jelly had
    // sum goes to the engine once at the end of the step. remote, held or kinematic bodies act like the floor -xlinka
    private RigidBody? _stepBody;
    private int _stepParticle = -1;

    private struct Pushed
    {
        public RigidBody Body;
        public RigidBodyMotion Motion;
        // before this frame's pushes, for WayIn
        public RigidBodyMotion Read;
        public float3 Linear;
        public float3 Angular;
        public bool Movable;
        // inside this body, treated as world while being let out, see FreeTrapped
        public bool Trapped;
        // support this body gave it this frame and the patch it spread over, see ResistTurning
        public float Bearing;
        public float3 PatchMin;
        public float3 PatchMax;
    }

    private Pushed[] _pushed = new Pushed[4];
    private int _pushedCount;

    // pushes below this on a sleeping body are dropped, or a jelly resting on a sleeping box wakes it every frame
    // with its weight and neither rests
    private const float WakeSpeed = 0.05f;

    private int PushedIndex(RigidBody body)
    {
        for (int i = 0; i < _pushedCount; i++)
        {
            if (ReferenceEquals(_pushed[i].Body, body))
                return _pushed[i].Movable ? i : -1;
        }
        if (_pushedCount == _pushed.Length)
            Array.Resize(ref _pushed, _pushed.Length * 2);
        var motion = default(RigidBodyMotion);
        bool movable = World?.Hook is IPhysicsContactHook hook && hook.TryGetMotion(body, out motion);
        _pushed[_pushedCount] = new Pushed { Body = body, Motion = motion, Read = motion, Movable = movable };
        int index = _pushedCount++;
        return movable ? index : -1;
    }

    bool ISoftBodyCollisionHandler.MovableContact(int index, in float3 point, in float3 normal, out float3 surfaceVelocity, out float inverseMass, out bool resting, out int pushedBody)
    {
        surfaceVelocity = float3.Zero;
        inverseMass = 0f;
        resting = false;
        pushedBody = -1;
        var body = _stepBody;
        if (body == null || index != _stepParticle || body.IsDestroyed)
            return false;
        int i = PushedIndex(body);
        if (i < 0 || _pushed[i].Trapped || HeldAsleep(body, _pushed[i].Motion.Sleeping))
            return false;
        pushedBody = i;
        ref var pushed = ref _pushed[i];
        surfaceVelocity = pushed.Motion.VelocityAt(point);
        inverseMass = pushed.Motion.InverseMassAt(point, normal);
        resting = (pushed.Motion.Sleeping || SettledLately(body)) && pushed.Linear == float3.Zero && pushed.Angular == float3.Zero;
        return inverseMass > 0f && float.IsFinite(inverseMass);
    }

    void ISoftBodyCollisionHandler.Push(int body, in float3 impulse, in float3 point)
    {
        if ((uint)body >= (uint)_pushedCount || !_pushed[body].Movable || _pushed[body].Body.IsDestroyed)
            return;
        ref var pushed = ref _pushed[body];
        var turn = float3.Cross(point - pushed.Motion.CenterOfMass, impulse);
        pushed.Motion.LinearVelocity += impulse * pushed.Motion.InverseMass;
        pushed.Motion.AngularVelocity += pushed.Motion.ApplyInverseInertia(turn);
        pushed.Linear += impulse;
        pushed.Angular += turn;

        // held up, the push lifts against gravity so it rests on this body
        var gravity = Gravity.Value;
        float g = gravity.Length;
        float lift = g > 1e-6f ? -float3.Dot(impulse, gravity) / g : 0f;
        if (lift > 0f && float.IsFinite(lift))
        {
            pushed.PatchMin = pushed.Bearing > 0f ? new float3(MathF.Min(pushed.PatchMin.x, point.x), MathF.Min(pushed.PatchMin.y, point.y), MathF.Min(pushed.PatchMin.z, point.z)) : point;
            pushed.PatchMax = pushed.Bearing > 0f ? new float3(MathF.Max(pushed.PatchMax.x, point.x), MathF.Max(pushed.PatchMax.y, point.y), MathF.Max(pushed.PatchMax.z, point.z)) : point;
            pushed.Bearing += lift;
        }
    }

    // TURNING ON A JELLY
    // point touches only take out speed along the normal so a box rocks forever, patch friction resists the turn -xlinka
    private void ResistTurning(ref Pushed pushed)
    {
        if (!(pushed.Bearing > 0f))
            return;
        float width = float3.Distance(pushed.PatchMin, pushed.PatchMax) * 0.5f;
        float most = MathF.Max(Friction.Value, 0f) * pushed.Bearing * width;
        if (!(most > 1e-9f) || !float.IsFinite(most))
            return;
        var turning = pushed.Read.AngularVelocity - _solver.Spin;
        var undo = -pushed.Motion.ApplyInertia(turning);
        float size = undo.Length;
        if (!(size > 1e-12f) || !float.IsFinite(size))
            return;
        if (size > most)
            undo *= most / size;
        pushed.Angular += undo;
    }

    // sends the frame's pushes to the engine, one impulse per body
    private void ApplyPushes()
    {
        var hook = World?.Hook as IPhysicsContactHook;
        LetGoUnheld(hook);
        if (_pushedCount == 0)
            return;
        for (int i = 0; i < _pushedCount; i++)
        {
            ref var pushed = ref _pushed[i];
            if (pushed.Movable && !pushed.Body.IsDestroyed)
            {
                ResistTurning(ref pushed);
                if (hook != null && AtRestOnThis(ref pushed))
                {
                    hook.Settle(pushed.Body);
                    double now = World?.Time.TotalTime ?? 0.0;
                    _settled[pushed.Body] = new SettledHere { At = now, Touched = now };
                    pushed = default;
                    continue;
                }
            }
            if (hook != null && pushed.Movable && !pushed.Body.IsDestroyed && (pushed.Linear != float3.Zero || pushed.Angular != float3.Zero))
            {
                bool rests = (pushed.Motion.Sleeping || SettledLately(pushed.Body))
                    && (pushed.Linear * pushed.Motion.InverseMass).Length + pushed.Motion.ApplyInverseInertia(pushed.Angular).Length * 0.25f < WakeSpeed;
                if (!rests)
                    hook.ApplyImpulse(pushed.Body, pushed.Linear, pushed.Angular);
            }
            pushed = default;
        }
        _pushedCount = 0;
        if (_held.Count > 0)
        {
            // kept a frame or two without touch, a box settling on a jelly separates by a hair now and then
            double now = World?.Time.TotalTime ?? 0.0;
            _heldGone.Clear();
            foreach (var (body, held) in _held)
            {
                if (now - held.Seen > RestTime || body.IsDestroyed)
                    _heldGone.Add(body);
            }
            foreach (var body in _heldGone)
                _held.Remove(body);
        }
    }

    // AT REST AGAINST A JELLY
    // support comes as an impulse between ticks so the engine never sees rest and neither box nor jelly sleeps,
    // bloody physics
    // host sleeps the box when its touched by this body, centre within 2.5 cm of half a second ago, not spinning
    private struct Held
    {
        public float3 Anchor;
        public float Time;
        public double Seen;
    }

    private readonly Dictionary<RigidBody, Held> _held = new();
    private readonly List<RigidBody> _heldGone = new();

    private const float RestDrift = 0.025f;
    private const float RestTurn = 1f;
    private const float RestTime = 0.5f;

    // a box this body put to sleep counts as world while asleep or the pressed faces spring wakes it, endlessly
    // this body wakes it when contact stops since the engine cant see what it stood on
    // reads awake till the next engine tick so it counts as asleep here for a moment
    private struct SettledHere
    {
        public double At;
        public double Touched;
    }

    private readonly Dictionary<RigidBody, SettledHere> _settled = new();
    private readonly List<RigidBody> _settledGone = new();
    private const double SettleGrace = 0.25;
    private const double SupportLost = 0.3;

    private bool SettledLately(RigidBody body)
        => _settled.TryGetValue(body, out var settled) && (World?.Time.TotalTime ?? 0.0) - settled.At < SettleGrace;

    // a body this one put to sleep that still sleeps, treated as world and marked still touched
    private bool HeldAsleep(RigidBody body, bool sleeping)
    {
        if (!_settled.TryGetValue(body, out var settled))
            return false;
        double now = World?.Time.TotalTime ?? 0.0;
        if (!sleeping && now - settled.At >= SettleGrace)
        {
            _settled.Remove(body);
            return false;
        }
        settled.Touched = now;
        _settled[body] = settled;
        return true;
    }

    private void LetGoUnheld(IPhysicsContactHook? hook)
    {
        if (_settled.Count == 0)
            return;
        double now = World?.Time.TotalTime ?? 0.0;
        _settledGone.Clear();
        foreach (var (body, settled) in _settled)
        {
            if (body.IsDestroyed || now - settled.Touched > SupportLost)
                _settledGone.Add(body);
        }
        foreach (var body in _settledGone)
        {
            _settled.Remove(body);
            if (!body.IsDestroyed)
                hook?.ApplyImpulse(body, float3.Zero, float3.Zero);
        }
    }

    private bool AtRestOnThis(ref Pushed pushed)
    {
        // only bodies touched this frame, a box merely nearby is the engine's business
        if (pushed.Read.Sleeping || pushed.Trapped || SettledLately(pushed.Body) || (pushed.Linear == float3.Zero && !(pushed.Bearing > 0f)))
            return false;
        var gravity = Gravity.Value;
        float frame = World?.Time.Delta ?? (1f / 60f);
        float still = gravity.Length * MathF.Max(frame, 1f / 60f) * 2f + 0.05f;
        var centre = pushed.Read.CenterOfMass;
        _held.TryGetValue(pushed.Body, out var held);
        held.Seen = World?.Time.TotalTime ?? 0.0;
        if (held.Time <= 0f || float3.Distance(centre, held.Anchor) > RestDrift
            || pushed.Read.AngularVelocity.Length > RestTurn || pushed.Read.LinearVelocity.Length > still)
        {
            held.Anchor = centre;
            held.Time = frame * 0.001f;
            _held[pushed.Body] = held;
            return false;
        }
        held.Time += frame;
        if (held.Time < RestTime)
        {
            _held[pushed.Body] = held;
            return false;
        }
        _held.Remove(pushed.Body);
        return true;
    }

    // WORLD CONTACT CACHE
    // query sphere grown by a margin so a miss gives a distance, no re-query till the particle travels that far
    // a particle ON a surface keeps the plane, periodic refresh and slide limit stop a phantom plane past an edge
    // anything in the near set turning, entering or leaving bins the lot -xlinka
    private struct WorldContact
    {
        public float3 Point;
        public float3 Normal;
        public float3 QueriedAt;
        public float Clearance;
        public float MotionAtQuery;
        public int Step;
        public int Epoch;
        public byte State;

        // rigid body owning this surface if any, pushes go back to it
        public RigidBody? Body;
    }

    private const byte ContactNone = 0;
    private const byte ContactClear = 1;
    private const byte ContactSurface = 2;

    private const int SurfaceRefreshSteps = 8;

    // slide along a cached plane, as a fraction of particle radius, past which it is re-queried
    private const float SurfaceSlideFraction = 0.25f;

    private WorldContact[] _contacts = Array.Empty<WorldContact>();
    private int _clearEpoch;
    private int _surfaceEpoch;
    private int _stepIndex;
    private float _nearMotion;
    private float _queryMargin;

    private void InvalidateContacts()
    {
        _clearEpoch++;
        _surfaceEpoch++;
        _nearMotion = 0f;
    }

    private bool ResolveAgainstWorld(int index, ref float3 position, float radius)
    {
        var contacts = _contacts;
        if ((uint)index >= (uint)contacts.Length)
        {
            if (!World!.Physics!.ResolveSphere(position, radius, _selfExclude, out var direct, out _))
                return false;
            position = direct;
            return true;
        }

        ref var c = ref contacts[index];
        switch (c.State)
        {
            case ContactClear when c.Epoch == _clearEpoch:
                {
                    float travelled = float3.Distance(position, c.QueriedAt) + (_nearMotion - c.MotionAtQuery);
                    if (travelled < c.Clearance)
                        return false;
                    break;
                }
            case ContactSurface when c.Epoch == _surfaceEpoch && _stepIndex - c.Step < SurfaceRefreshSteps:
                {
                    var offset = position - c.QueriedAt;
                    float along = float3.Dot(offset, c.Normal);
                    var slide = offset - c.Normal * along;
                    float limit = radius * SurfaceSlideFraction;
                    if (slide.LengthSquared < limit * limit)
                    {
                        float depth = float3.Dot(position - c.Point, c.Normal);
                        if (depth >= radius)
                            return false;
                        position += c.Normal * (radius - depth);
                        return true;
                    }
                    break;
                }
        }
        return QueryWorld(index, ref c, ref position, radius);
    }

    private bool QueryWorld(int index, ref WorldContact c, ref float3 position, float radius)
    {
        float margin = _queryMargin;
        c.Step = _stepIndex;
        c.MotionAtQuery = _nearMotion;
        c.Body = null;

        float3 corrected, normal;
        Slot? met = null;
        bool found = World!.Hook is IPhysicsContactHook contactHook
            ? contactHook.ResolveSphere(position, radius + margin, _selfExclude, out corrected, out normal, out met)
            : World.Physics!.ResolveSphere(position, radius + margin, _selfExclude, out corrected, out normal);
        if (!found)
        {
            c.State = ContactClear;
            c.Epoch = _clearEpoch;
            c.QueriedAt = position;
            c.Clearance = margin;
            return false;
        }

        // the grown sphere's rest point is the nearest surface point. its distance along the normal is the real
        // clearance
        // the push-out for the true radius comes from the same point
        var point = corrected - normal * (radius + margin);
        float depth = float3.Dot(position - point, normal);
        if (depth >= radius)
        {
            c.State = ContactClear;
            c.Epoch = _clearEpoch;
            c.QueriedAt = position;
            c.Clearance = depth - radius;
            return false;
        }

        var body = met?.GetComponent<RigidBody>();
        if (body != null)
            WayIn(index, body, met!, position, radius, ref point, ref normal);
        position = point + normal * radius;
        c.State = ContactSurface;
        c.Epoch = _surfaceEpoch;
        c.Point = point;
        c.Normal = normal;
        c.QueriedAt = position;
        c.Body = body;
        return true;
    }

    // moving bodies need an entry-side test rather than the nearest exit
    // ray back through closed bodies and sweep fast open sheets against motion - xlinka
    private void WayIn(int index, RigidBody body, Slot met, in float3 position, float radius, ref float3 point, ref float3 normal)
    {
        int i = PushedIndex(body);
        // trapped inside, take the nearest exit. a sleeping body came in no way at all so treat it as world
        // raying against a box a jelly lies on flips the same particles between faces every step and the jelly crawls
        // at 0.5 m/s beside a box that never moves, absolute pain
        if (i < 0 || _pushed[i].Trapped || _pushed[i].Read.Sleeping)
            return;
        var velocity = _pushed[i].Read.VelocityAt(point);
        float speed = velocity.Length;
        float travel = speed * FrameReach();
        if (!float.IsFinite(travel))
            return;
        float3 back;
        float reach;
        if (_solver.InwardAt(index, out var inward))
        {
            back = inward;
            reach = travel + radius * 2f;
        }
        else if (travel > radius)
        {
            back = velocity * (1f / speed);
            reach = travel + radius;
        }
        else
        {
            return;
        }
        if (float3.Dot(normal, back) > 0.7f)
            return;
        if (World!.Physics!.Raycast(position + back * reach, -back, reach, _selfExclude, out var hit)
            && (ReferenceEquals(hit.Slot, met) || ReferenceEquals(hit.Slot?.GetComponent<RigidBody>(), body))
            && float3.Dot(hit.Normal, back) > 0f)
        {
            // straight out of that face, wherever the ray crossed it
            normal = hit.Normal;
            point = position - normal * float3.Dot(position - hit.Point, normal);
        }
    }

    private static bool IsFinite(in float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    // LET OUT
    // rigid body centred inside a closed jelly is held like the world and squeezed out the nearest face
    // too heavy and pushing stops after 1.5 s, stays held like the world so both sleep -xlinka
    private struct Trap
    {
        public float Time;
        public ulong Frame;
        public double Inside;
    }

    private readonly Dictionary<RigidBody, Trap> _trapped = new();
    private readonly List<RigidBody> _trapGone = new();
    private ulong _trapFrame;

    private const float TrapGiveUp = 1.5f;
    private const float TrapLetOutTime = 0.2f;
    private const float TrapSqueeze = 4f;
    private const float TrapForget = 1f;

    // true if the body is inside this one this frame, it takes no samples then
    private bool FreeTrapped(RigidBody body, Slot slot, int i)
    {
        if (!_solver.IsClosed)
            return false;
        ref var pushed = ref _pushed[i];
        var centre = pushed.Read.CenterOfMass;
        var half = _boundsSize * 0.5f;
        var offset = centre - _boundsCentre;
        bool known = _trapped.TryGetValue(body, out var trap);
        double now = World?.Time.TotalTime ?? 0.0;
        if (MathF.Abs(offset.x) > half.x || MathF.Abs(offset.y) > half.y || MathF.Abs(offset.z) > half.z
            || !_solver.Encloses(centre) || !_solver.NearestSurface(centre, out var surface, out var outward))
        {
            // a given-up body stays treated as world for a second after it seems out
            // in a surface pocket its centre goes in and out with every wobble, each entry restarts the 1.5 s push
            // and neither ever sleeps
            if (known && trap.Time >= TrapGiveUp && now - trap.Inside < TrapForget)
            {
                trap.Frame = _trapFrame;
                _trapped[body] = trap;
                pushed.Trapped = true;
                return true;
            }
            return false;
        }

        trap.Frame = _trapFrame;
        trap.Inside = now;
        float frame = World?.Time.Delta ?? (1f / 60f);
        pushed.Trapped = true;
        if (trap.Time < TrapGiveUp)
        {
            trap.Time += frame;
            // distance the centre must travel along the face normal to clear it
            float depth = MathF.Max(float3.Dot(surface - centre, outward), 0f);
            float reach = 0f;
            var toWorld = slot.LocalToWorld;
            foreach (var collider in slot.GetComponents<Collider>())
            {
                if (collider == null || collider.IsDestroyed || !collider.Enabled)
                    continue;
                var local = collider.GetLocalBounds();
                if (local.IsEmpty)
                    continue;
                var box = local.Transformed(toWorld);
                var size = box.Max - box.Min;
                reach = MathF.Max(reach, 0.5f * (MathF.Abs(outward.x) * size.x + MathF.Abs(outward.y) * size.y + MathF.Abs(outward.z) * size.z));
            }
            float want = (depth + reach) / TrapLetOutTime;
            float along = float3.Dot(pushed.Motion.LinearVelocity, outward);
            float inverseMass = pushed.Motion.InverseMass;
            if (want > along && inverseMass > 0f)
            {
                var gravity = Gravity.Value;
                float most = TrapSqueeze * MathF.Max(Mass.Value, 1e-3f) * gravity.Length * frame;
                float give = MathF.Min((want - along) / inverseMass, most);
                if (give > 0f && float.IsFinite(give))
                {
                    pushed.Motion.LinearVelocity += outward * (give * inverseMass);
                    pushed.Linear += outward * give;
                }
            }
        }
        _trapped[body] = trap;
        return true;
    }

    // physics runs on its own clock, two ticks in one frame move a body twice what the frames length gives
    private float FrameReach() => MathF.Max(World?.Time.Delta ?? (1f / 60f), 1f / 60f) * 2f;

    // sleeping body keeps its samples, a drop lets go of the held strain and the face springs up and wakes it
    private void MarkGivingBodies()
    {
        _solver.ClearSampleZones();
        _trapFrame++;
        if (!_worldNear || !CollideWithWorld.Value || World == null)
        {
            _trapped.Clear();
            return;
        }
        float radius = MathF.Max(ParticleRadius.Value, 0f);
        float reach = FrameReach();
        for (int n = 0; n < _nearSlots.Count; n++)
        {
            var slot = _nearSlots[n];
            if (slot == null || slot.IsDestroyed)
                continue;
            var body = slot.GetComponent<RigidBody>();
            if (body == null || body.IsDestroyed)
                continue;
            int i = PushedIndex(body);
            if (i < 0)
                continue;
            if (FreeTrapped(body, slot, i))
                continue;
            bool any = false;
            var min = float3.Zero;
            var max = float3.Zero;
            var toWorld = slot.LocalToWorld;
            foreach (var collider in slot.GetComponents<Collider>())
            {
                if (collider == null || collider.IsDestroyed || !collider.Enabled)
                    continue;
                var local = collider.GetLocalBounds();
                if (local.IsEmpty)
                    continue;
                var box = local.Transformed(toWorld);
                min = any ? new float3(MathF.Min(min.x, box.Min.x), MathF.Min(min.y, box.Min.y), MathF.Min(min.z, box.Min.z)) : box.Min;
                max = any ? new float3(MathF.Max(max.x, box.Max.x), MathF.Max(max.y, box.Max.y), MathF.Max(max.z, box.Max.z)) : box.Max;
                any = true;
            }
            if (!any)
                continue;
            // sweep along velocity only. grown in all directions a fast box queries every jelly sample each step
            // before arrival and 25 at once stretch the frame to four engine ticks between looks, shit
            var sweep = _pushed[i].Read.LinearVelocity * reach;
            if (!IsFinite(sweep))
                continue;
            var pad = new float3(radius, radius, radius);
            _solver.AddSampleZone(
                new float3(min.x + MathF.Min(sweep.x, 0f), min.y + MathF.Min(sweep.y, 0f), min.z + MathF.Min(sweep.z, 0f)) - pad,
                new float3(max.x + MathF.Max(sweep.x, 0f), max.y + MathF.Max(sweep.y, 0f), max.z + MathF.Max(sweep.z, 0f)) + pad);
        }
        if (_trapped.Count > 0)
        {
            _trapGone.Clear();
            foreach (var (body, trap) in _trapped)
            {
                if (trap.Frame != _trapFrame)
                    _trapGone.Add(body);
            }
            foreach (var body in _trapGone)
                _trapped.Remove(body);
        }
        if (_solver.SampleZoneCount == 0)
            return;
        int samples = _solver.EnsureFaceSamples(MathF.Max(radius, 0.005f) * 2.5f);
        int needed = _solver.ParticleCount + samples;
        if (_contacts.Length < needed)
            Array.Resize(ref _contacts, needed);
    }

    // COLLIDER SNAPSHOT -xlinka
    private SpringColliderShape[] _shapes = Array.Empty<SpringColliderShape>();
    private int _shapeCount;

    // culling slack on body bounds in metres, per-step particle travel caps at a couple of edge lengths and colliders get swung
    private const float BroadphaseMotionMargin = 0.25f;

    private void SnapshotColliders()
    {
        _shapeCount = 0;
        _solver.CollidersNear = false;
        float radius = MathF.Max(ParticleRadius.Value, 0f);
        _solver.ComputeBounds(radius, out var centre, out var size);
        _boundsCentre = centre;
        _boundsSize = size;

        var bones = CollideWithWorld.Value ? SpringChainManager.For(World) : null;
        bones?.EnsurePlayerColliders();
        int players = bones?.PlayerColliderCount ?? 0;
        int count = Colliders.Count + players;
        if (count == 0)
            return;
        if (_shapes.Length < count)
            _shapes = new SpringColliderShape[System.Math.Max(count, 4)];

        var half = size * 0.5f;
        var min = centre - half;
        var max = centre + half;
        float margin = _solver.AverageEdgeLength * 2f + BroadphaseMotionMargin;

        foreach (var collider in Colliders)
        {
            if (collider == null || !collider.TryGetShape(out var shape))
                continue;
            if (!shape.BoundsOverlap(in min, in max, margin))
                continue;
            _shapes[_shapeCount++] = shape;
        }

        // worn colliders are trigger sensors excluded from these queries
        // use bone-manager heads and hands to honour AffectOthersBones without including grab sensors - xlinka
        if (bones == null)
            return;

        // body capsule ignores the wearers own garment, skirts and capes hang inside its radius and would get shoved
        // off
        // wearers head and hands still count. nearby users keep the solver awake so cloth on a hand reacts
        var wearer = Slot.ActiveUser;
        var playerShapes = bones.PlayerColliders;
        for (int i = 0; i < players && _shapeCount < _shapes.Length; i++)
        {
            var shape = playerShapes[i];
            if (shape.SoftBodyOnly && wearer != null && ReferenceEquals(shape.Owner, wearer))
                continue;
            if (!shape.BoundsOverlap(in min, in max, margin))
                continue;
            _shapes[_shapeCount++] = shape;
            _solver.CollidersNear = true;
        }
    }

    internal void WriteBack()
    {
        _redraw = false;
        var deformed = _deformed;
        var map = _map;
        if (deformed == null || map == null || deformed.IsDestroyed)
            return;

        // WriteLocalPositions returns false when nothing moved since the last upload. the ArrayMesh rebuild is the
        // priciest bloody step per frame so a settled cloth/jelly skips it and does no GPU work -xlinka
        if (!_solver.WriteLocalPositions(this, _particleLocal, ref _uploadedLocal))
            return;
        if (deformed.VertexCount != map.VertexCount)
            return;
        map.Displace(_particleLocal, map.ParticleRest, deformed.BasePositions, _vertexOut);
        deformed.UpdatePositions(_vertexOut);
    }

    // INSPECTOR

    private string Describe()
    {
        var source = SourceMesh.Target;
        string name = source?.Slot?.SlotName.Value ?? "";
        return source switch
        {
            SkinnedMeshRenderer when _follows => $"skin of '{name}', following its pose",
            SkinnedMeshRenderer => $"skin of '{name}', baked as posed",
            MeshRenderer => $"what the renderer on '{name}' draws",
            DeformableMesh when _bendsSource => $"'{name}', bent where it is",
            null => "nothing",
            _ => $"{source.GetType().Name} on '{name}'",
        };
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var source = SourceMesh.Target;
        if (source == null)
        {
            InspectorStats.AddRow(ui, "Inspector.Asset.Source".AsLocale("Source"), "Inspector.Squishy.NoSource".AsLocale("none: a mesh or a renderer of one"));
            return;
        }
        InspectorStats.AddRow(ui, "Inspector.Asset.Source".AsLocale("Source"), _status ?? Describe());
        var map = _map;
        if (!_built || map == null)
            return;

        InspectorStats.AddRow(ui, "Inspector.Squishy.Particles".AsLocale("Particles"),
            "Inspector.Squishy.ParticleCount".AsLocale("{0} for {1} vertices", map.ParticleCount, map.VertexCount));
        if (map.Simplified)
            InspectorStats.AddRow(ui, LocaleText.Empty, "Inspector.Squishy.Simplified".AsLocale("simplified to fit MaxParticles"));
        InspectorStats.AddRow(ui, "Inspector.Squishy.Pinned".AsLocale("Pinned"), $"{_solver.PinnedCount:N0}");
        if (_skin != null)
        {
            InspectorStats.AddRow(ui, "Inspector.Squishy.HeldBy".AsLocale("Held by"), _heldBy);
            InspectorStats.AddRow(ui, "Inspector.Squishy.Drawn".AsLocale("Drawn here"), _skinTriangles == null
                ? "Inspector.Squishy.WholeMesh".AsLocale("whole mesh, {0} triangles", _skinTriangleCount)
                : "Inspector.Squishy.SomeTriangles".AsLocale("{0} of {1} triangles", _skinTriangleCount, _skinTriangles.Length));
            if (_skinTriangles == null && SimulateBones.Count == 0 && map.VertexCount > 4000)
                InspectorStats.AddRow(ui, LocaleText.Empty, "Inspector.Squishy.Costly".AsLocale("costly: name a part in SimulateBones"));
        }
        InspectorStats.AddRow(ui, "Inspector.Physics.Simulation".AsLocale("Simulation"), _solver.ComputeStatus);
        InspectorStats.AddRow(ui, "Inspector.Squishy.GpuBuffers".AsLocale("GPU buffers"), $"{_solver.GpuBytes / 1048576.0:F2} MiB");
        InspectorStats.AddRow(ui, "Inspector.Squishy.LastStep".AsLocale("Last step"), $"{_lastStepMs:F2} ms");
    }
}
