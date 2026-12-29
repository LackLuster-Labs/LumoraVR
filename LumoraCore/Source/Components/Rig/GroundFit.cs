// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// probe all legs before solving and tilt feet only after the final leg
// ground height is relative to this slot - xlinka
[ComponentCategory("Utility/Rig")]
public class GroundFit : Component, IChainCompanion
{
    public readonly SyncList<SyncRef<ChainSolver>> Legs = new();
    public readonly SyncRef<Slot> Pelvis = new();
    public readonly SyncRef<Slot> CharacterRoot = new();

    public readonly Sync<float> Weight = new(1f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxStep = new(0.5f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HeightOffset = new(0f);
    public readonly Sync<float> FootSpeed = new(2.5f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FootRadius = new(0.15f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FootCenterOffset = new(0f);
    public readonly Sync<float> Prediction = new(0.05f);
    public readonly Sync<float> FootRotationWeight = new(1f);
    public readonly Sync<float> FootRotationSpeed = new(7f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxFootRotationAngle = new(45f);
    // up is this slots up instead of the worlds
    public readonly Sync<bool> RotateWithRoot = new(false);
    public readonly Sync<float> PelvisSpeed = new(5f);
    public readonly Sync<float> PelvisDamper = new(0f);
    public readonly Sync<float> LowerPelvisWeight = new(1f);
    public readonly Sync<float> LiftPelvisWeight = new(0f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> RootProbeRadius = new(0.1f);
    public readonly Sync<bool> OverstepFallsDown = new(true);
    public readonly Sync<GroundQuality> Quality = new(GroundQuality.Best);
    public readonly Sync<float> RootRotationWeight = new(0f);
    public readonly Sync<float> RootRotationSpeed = new(5f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxRootRotationAngle = new(45f);

    private readonly List<ChainSolver> _riding = new();
    private readonly List<GroundFoot> _feet = new();
    private readonly List<Slot> _exclude = new(1);
    private ulong _solvedFrame = ulong.MaxValue;
    private int _solvedLegs;
    private float _pelvisHeight;
    private float _damper;
    private float3 _lastRoot;
    private bool _hasLastRoot;
    private bool _rootGrounded;
    private float3 _pelvisRest;
    private float3 _pelvisSolved;
    private bool _pelvisSet;
    private float _lastWeight = 1f;

    public override void OnStart()
    {
        base.OnStart();
        Ride();
    }

    public override void OnDestroy()
    {
        foreach (var solver in _riding)
            solver.Companions.Remove(this);
        _riding.Clear();
        base.OnDestroy();
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (IsStarted && (member is ISyncRef || member is Lumora.Core.Networking.Sync.ISyncList))
            Ride();
    }

    private void Ride()
    {
        foreach (var solver in _riding)
            solver.Companions.Remove(this);
        _riding.Clear();
        _feet.Clear();
        for (int i = 0; i < Legs.Count; i++)
        {
            if (Legs[i]?.Target is not { IsDestroyed: false } solver)
                continue;
            _riding.Add(solver);
            _feet.Add(new GroundFoot());
            if (!solver.Companions.Contains(this))
                solver.Companions.Add(this);
        }
        if (Pelvis.Target is { IsDestroyed: false } pelvis)
        {
            _pelvisRest = pelvis.LocalPosition.Value;
            _pelvisSolved = _pelvisRest;
            _pelvisSet = true;
        }
    }

    private float3 Up => RotateWithRoot.Value && Slot != null ? Slot.GlobalRotation * new float3(0f, 1f, 0f) : new float3(0f, 1f, 0f);

    private float Vertical(float3 a, float3 b)
    {
        if (RotateWithRoot.Value && Slot != null)
            return (Slot.GlobalRotation.Inverse * (a - b)).y;
        return a.y - b.y;
    }

    private float3 Flatten(float3 v)
    {
        var up = Up;
        return v - up * float3.Dot(v, up);
    }

    void IChainCompanion.CompanionLinks(RigLinks links)
    {
        links.WritePosition(Pelvis.Target);
        links.ReadPosition(Slot);
        links.ReadRotation(CharacterRoot.Target);
    }

    void IChainCompanion.BeforeSolve(ChainSolver solver)
    {
        int index = _riding.IndexOf(solver);
        if (index < 0)
            return;
        float weight = RigMath.Clamp01(Weight.Value);
        if (!ShouldRunUpdate || weight <= 0f)
        {
            // switched off the legs go limp, they keep no goal of their own
            solver.GoalWeight = 0f;
            _lastWeight = 0f;
            return;
        }
        _lastWeight = weight;
        ulong frame = World?.Time?.UpdateIndex ?? 0;
        if (_solvedFrame != frame)
        {
            _solvedFrame = frame;
            _solvedLegs = 0;
            Ground(weight);
        }
        var foot = _feet[index];
        if (foot.Bone != null)
            foot.Before = foot.Bone.GlobalRotation;
        solver.Goal = foot.Goal;
        solver.GoalWeight = weight;
    }

    void IChainCompanion.AfterSolve(ChainSolver solver)
    {
        if (!ShouldRunUpdate || _lastWeight <= 0f)
            return;
        int index = _riding.IndexOf(solver);
        if (index < 0)
            return;
        _solvedLegs++;
        if (_solvedLegs < _feet.Count)
            return;
        _solvedLegs = 0;
        float weight = RigMath.Clamp01(Weight.Value);
        foreach (var foot in _feet)
            foot.Bone?.SetGlobalRotationSilently((RigMath.Slerp(floatQ.Identity, foot.TiltOffset, weight) * foot.Before).Normalized);
        if (Pelvis.Target is { IsDestroyed: false } pelvis)
            _pelvisSolved = pelvis.LocalPosition.Value;
    }

    private void Ground(float weight)
    {
        var root = Slot;
        if (root == null)
            return;
        float delta = World?.Time?.Delta ?? 1f / 60f;
        if (delta <= 0f)
            return;
        TurnRoot(delta);
        _exclude.Clear();
        _exclude.Add(TopOf(root));
        float maxStep = MathF.Max(0f, MaxStep.Value);
        var up = Up;

        for (int i = 0; i < _feet.Count; i++)
            _feet[i].Bone = _riding[i].Foot;

        // where the pelvis was put before this frames offset, unless something else moved it since
        var pelvis = Pelvis.Target;
        if (pelvis != null && !pelvis.IsDestroyed && _pelvisSet)
        {
            var now = pelvis.LocalPosition.Value;
            if (float3.DistanceSquared(now, _pelvisSolved) > 1e-14f)
                _pelvisRest = now;
            else
                pelvis.LocalPosition.SetValueSilently(_pelvisRest, change: true);
        }

        _rootGrounded = RootHit(maxStep, up);
        float lowest = float.NegativeInfinity, highest = float.PositiveInfinity;
        bool grounded = false;
        foreach (var foot in _feet)
        {
            if (foot.Bone == null || foot.Bone.IsDestroyed || maxStep <= 0f)
                continue;
            Probe(foot, maxStep, up, delta);
            lowest = MathF.Max(lowest, foot.Offset);
            highest = MathF.Min(highest, foot.Offset);
            grounded |= foot.Grounded;
        }
        if (_feet.Count == 0)
        {
            lowest = 0f;
            highest = 0f;
        }
        lowest = MathF.Max(lowest, 0f);
        highest = MathF.Min(highest, 0f);
        float target = -lowest * LowerPelvisWeight.Value + -highest * LiftPelvisWeight.Value;
        if (!_rootGrounded)
            target = 0f;
        _pelvisHeight += (target - _pelvisHeight) * RigMath.Clamp01(delta * PelvisSpeed.Value);
        var rootPosition = root.GlobalPosition;
        if (_hasLastRoot)
        {
            var moved = rootPosition - _lastRoot;
            _damper = Toward(_damper, grounded ? 1f : 0f, 1f, 10f, delta);
            _pelvisHeight -= Vertical(moved, float3.Zero) * PelvisDamper.Value * _damper;
        }
        _lastRoot = rootPosition;
        _hasLastRoot = true;
        if (pelvis != null && !pelvis.IsDestroyed)
            pelvis.SetGlobalPositionSilently(pelvis.GlobalPosition + up * (_pelvisHeight * weight));
    }

    private static Slot TopOf(Slot slot)
    {
        var top = slot.World?.RootSlot;
        var at = slot;
        while (at.Parent != null && !ReferenceEquals(at.Parent, top))
            at = at.Parent;
        return at;
    }

    private void TurnRoot(float delta)
    {
        float weight = RigMath.Clamp01(RootRotationWeight.Value);
        if (CharacterRoot.Target is not { IsDestroyed: false } root || weight <= 0f || RootRotationSpeed.Value <= 0f || !_rootGrounded || _feet.Count == 0)
            return;
        var normal = LegsNormal();
        var up = root.GlobalRotation * new float3(0f, 1f, 0f);
        var turn = RigMath.RotateTowards(floatQ.Identity, RigMath.FromTo(up, normal), MaxRootRotationAngle.Value);
        root.SetGlobalRotationSilently(RigMath.Slerp(root.GlobalRotation, (turn * root.GlobalRotation).Normalized, RigMath.Clamp01(delta * RootRotationSpeed.Value * weight)));
    }

    // the up of the plane through the grounded feet, plain up with fewer than three
    private float3 LegsNormal()
    {
        var up = Up;
        if (_feet.Count < 3)
            return up;
        var normal = float3.Zero;
        for (int i = 0; i + 2 < _feet.Count; i++)
        {
            var n = float3.Cross(_feet[i + 1].Goal - _feet[i].Goal, _feet[i + 2].Goal - _feet[i].Goal);
            if (float3.Dot(n, up) < 0f)
                n = -n;
            normal += n;
        }
        return normal.LengthSquared > 1e-12f ? normal.Normalized : up;
    }

    private bool RootHit(float maxStep, float3 up)
    {
        if (maxStep <= 0f || _feet.Count == 0)
            return false;
        var center = float3.Zero;
        int counted = 0;
        foreach (var foot in _feet)
        {
            if (foot.Bone == null)
                continue;
            center += foot.Bone.GlobalPosition;
            counted++;
        }
        if (counted == 0)
            return false;
        center /= counted;
        float reach = maxStep * 11f;
        // the root probe is a ray here, the sphere sweep has no skip list -xlinka
        if (!Cast(center + up * maxStep, -up, reach, out var hit))
            return false;
        return hit.Distance < maxStep * 2f;
    }

    private bool Cast(float3 origin, float3 direction, float distance, out PhysicsRaycastHit hit)
    {
        hit = default;
        var world = World;
        if (world == null)
            return false;
        return world.Physics.Raycast(in origin, in direction, distance, _exclude, out hit);
    }

    // a ray that misses gives the point maxStep twice below the foot, flat
    private PhysicsRaycastHit Down(float3 from, float maxStep, float3 up, out bool found)
    {
        found = Cast(from + up * maxStep, -up, maxStep * 3f, out var hit);
        if (!found)
            hit = new PhysicsRaycastHit { Point = from - up * maxStep * 2f, Normal = up, Distance = maxStep * 3f };
        return hit;
    }

    private void Probe(GroundFoot foot, float maxStep, float3 up, float delta)
    {
        var bone = foot.Bone!;
        var position = bone.GlobalPosition;
        var velocity = foot.HasLast ? Flatten((position - foot.LastPosition) / delta) : float3.Zero;
        foot.LastPosition = position;
        foot.HasLast = true;
        var prediction = velocity * Prediction.Value;
        var quality = FootRadius.Value <= 0f ? GroundQuality.Fastest : Quality.Value;
        var forward = Slot.GlobalRotation * new float3(0f, 0f, 1f);
        var centerOffset = forward * (FootRadius.Value + FootCenterOffset.Value);
        foot.Grounded = false;
        foot.Height = float.PositiveInfinity;
        switch (quality)
        {
            case GroundQuality.Fastest:
                {
                    var hit = Down(position + prediction, maxStep, up, out bool found);
                    foot.Grounded = found;
                    foot.ToNormal = RigMath.FromTo(up, hit.Normal);
                    foot.Height = HeightFromGround(position, hit.Point, up);
                    break;
                }
            case GroundQuality.Simple:
                {
                    var heel = Down(position, maxStep, up, out bool a);
                    var toe = Down(position + centerOffset + prediction, maxStep, up, out bool b);
                    var side = Down(position + (Slot.GlobalRotation * new float3(1f, 0f, 0f)) * (FootRadius.Value * 0.5f), maxStep, up, out bool c);
                    foot.Grounded = a || b || c;
                    var normal = float3.Cross(toe.Point - heel.Point, side.Point - heel.Point);
                    normal = normal.LengthSquared > 1e-14f ? normal.Normalized : up;
                    if (float3.Dot(normal, up) < 0f)
                        normal = -normal;
                    ToPlane(foot, position, Toward(up, normal, MaxFootRotationAngle.Value * RigMath.Deg, delta), heel.Point, heel.Point, maxStep, up);
                    break;
                }
            default:
                {
                    // the swept probe is a ray down the middle of the sweep, there is no sweep with a skip list -xlinka
                    var heel = Down(position, maxStep, up, out bool a);
                    var ahead = Down(position + centerOffset + prediction, maxStep, up, out bool b);
                    foot.Grounded = a || b;
                    ToPlane(foot, position, ahead.Normal, ahead.Point, heel.Point, maxStep, up);
                    break;
                }
        }
        float wanted = MathF.Max(-maxStep, MathF.Min(maxStep, foot.Height));
        if (!_rootGrounded)
            wanted = 0f;
        float speed = FootSpeed.Value;
        foot.Offset = Toward(foot.Offset, wanted, speed, speed, delta);
        foot.Offset += (wanted - foot.Offset) * RigMath.Clamp01(delta * speed);
        float legHeight = Vertical(position, Slot.GlobalPosition);
        float allowed = System.Math.Clamp(maxStep - legHeight, 0f, maxStep);
        foot.Offset = MathF.Max(foot.Offset, -allowed);

        float maxAngle = MaxFootRotationAngle.Value;
        var tiltTarget = maxAngle <= 0f ? floatQ.Identity : maxAngle >= 180f ? foot.ToNormal : RigMath.RotateTowards(floatQ.Identity, foot.ToNormal, maxAngle);
        foot.Tilt = RigMath.Slerp(foot.Tilt, tiltTarget, RigMath.Clamp01(delta * FootRotationSpeed.Value));
        foot.Goal = position - up * foot.Offset;
        float tiltWeight = RigMath.Clamp01(FootRotationWeight.Value);
        foot.TiltOffset = tiltWeight >= 1f ? foot.Tilt : RigMath.Slerp(floatQ.Identity, foot.Tilt, tiltWeight);
    }

    private void ToPlane(GroundFoot foot, float3 position, float3 normal, float3 planePoint, float3 heelPoint, float maxStep, float3 up)
    {
        foot.ToNormal = RigMath.FromTo(up, normal);
        var start = position + up * maxStep;
        float along = float3.Dot(planePoint - start, normal);
        float rate = float3.Dot(-up, normal);
        var onPlane = MathF.Abs(rate) > 1e-9f ? start + -up * (along / rate) : planePoint;
        foot.Height = HeightFromGround(position, onPlane, up);
        foot.Height = MathF.Min(foot.Height, HeightFromGround(position, heelPoint, up));
    }

    private float HeightFromGround(float3 foot, float3 hit, float3 up)
    {
        float rootOffset = Vertical(foot, Slot.GlobalPosition - up * HeightOffset.Value);
        return Vertical(foot, hit) - rootOffset;
    }

    private static float Toward(float value, float target, float up, float down, float delta)
    {
        if (value == target)
            return target;
        if (value < target)
            return MathF.Min(target, value + delta * up);
        return MathF.Max(target, value - delta * down);
    }

    // turns from toward to by at most an angle
    private static float3 Toward(float3 from, float3 to, float maxRadians, float delta)
    {
        float angle = RigMath.Angle(from, to) * RigMath.Deg;
        if (angle <= maxRadians || angle < 1e-6f)
            return to.Normalized;
        var turn = floatQ.Slerp(floatQ.Identity, RigMath.FromTo(from, to), maxRadians / angle);
        return (turn * from).Normalized;
    }
}
