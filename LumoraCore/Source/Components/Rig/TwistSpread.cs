// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// Preserves the child rotation. Runs immediately after Solver when set, otherwise independently.
[ComponentCategory("Utility/Rig")]
[DefaultUpdateOrder(RigSchedule.Order)]
public class TwistSpread : Component, IRigStep, IChainCompanion
{
    public readonly SyncRef<ChainSolver> Solver = new();

    // empty means this slots parent and first child
    public readonly SyncRef<Slot> ParentBone = new();
    public readonly SyncRef<Slot> ChildBone = new();

    public readonly Sync<float> Weight = new(1f);

    // 0 follows the parent, 1 the child
    public readonly Sync<float> Crossfade = new(0.5f);

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> TwistOffset = new(0f);

    private ChainSolver? _riding;
    private bool _set;
    private Slot? _parent, _child;
    private float3 _twistAxis, _axis, _fromParent, _fromChild;

    public override void OnStart()
    {
        base.OnStart();
        Ride();
        if (World != null)
            RigSchedule.For(World).Add(this);
    }

    public override void OnUpdate(float delta)
    {
        if (World != null)
            RigSchedule.For(World).Pulse(this, UpdateOrder);
    }

    public override void OnDestroy()
    {
        _riding?.Companions.Remove(this);
        _riding = null;
        if (World != null)
            RigSchedule.For(World).Remove(this);
        base.OnDestroy();
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (IsStarted && ReferenceEquals(member, Solver))
            Ride();
        if (IsStarted && member is ISyncRef)
            _set = false;
    }

    private void Ride()
    {
        var solver = Solver.Target is { IsDestroyed: false } s ? s : null;
        if (ReferenceEquals(solver, _riding))
            return;
        _riding?.Companions.Remove(this);
        _riding = solver;
        if (solver != null && !solver.Companions.Contains(this))
            solver.Companions.Add(this);
        if (World != null)
            RigSchedule.For(World).Touch(this);
    }

    public bool RigLive => _riding == null && ShouldRunUpdate;

    public void RigLinks(RigLinks links)
    {
        if (_riding == null)
            OwnLinks(links);
    }

    void IChainCompanion.CompanionLinks(RigLinks links) => OwnLinks(links);

    private void OwnLinks(RigLinks links)
    {
        var slot = Slot;
        if (slot == null)
            return;
        links.WriteRotation(slot);
        var child = ChildBone.Target ?? (slot.ChildCount > 0 ? slot.Children[0] : null);
        links.WriteRotation(child);
        links.ReadRotation(ParentBone.Target ?? slot.Parent);
    }

    public void RigRest() { }

    public void RigStep(float delta) => Relax();

    void IChainCompanion.BeforeSolve(ChainSolver solver) { }

    void IChainCompanion.AfterSolve(ChainSolver solver)
    {
        if (ShouldRunUpdate)
            Relax();
    }

    private bool Setup()
    {
        var slot = Slot;
        if (slot == null)
            return false;
        _parent = ParentBone.Target is { IsDestroyed: false } p ? p : slot.Parent;
        _child = ChildBone.Target is { IsDestroyed: false } c ? c : slot.ChildCount > 0 ? slot.Children[0] : null;
        if (_parent == null || _child == null)
            return false;
        _twistAxis = slot.GlobalRotation.Inverse * (_child.GlobalPosition - slot.GlobalPosition);
        _axis = RigMath.Shuffled(_twistAxis);
        var axisWorld = slot.GlobalRotation * _axis;
        _fromParent = _parent.GlobalRotation.Inverse * axisWorld;
        _fromChild = _child.GlobalRotation.Inverse * axisWorld;
        _set = true;
        return true;
    }

    public void Relax()
    {
        if (!_set && !Setup())
            return;
        var slot = Slot;
        float weight = Weight.Value;
        if (weight <= 0f || _parent == null || _child == null || _parent.IsDestroyed || _child.IsDestroyed)
            return;
        var rotation = slot.GlobalRotation;
        var twistOffset = floatQ.AxisAngle(rotation * _twistAxis, TwistOffset.Value * RigMath.Deg);
        rotation = (twistOffset * rotation).Normalized;
        var fromParent = twistOffset * (_parent.GlobalRotation * _fromParent);
        var fromChild = twistOffset * (_child.GlobalRotation * _fromChild);
        var relaxed = RigMath.Slerp(fromParent, fromChild, Crossfade.Value);
        var frame = RigMath.Look(rotation * _axis, rotation * _twistAxis);
        relaxed = frame.Inverse * relaxed;
        float angle = System.MathF.Atan2(relaxed.x, relaxed.z);
        var childRotation = _child.GlobalRotation;
        slot.SetGlobalRotationSilently((floatQ.AxisAngle(rotation * _twistAxis, angle * weight) * rotation).Normalized);
        _child.SetGlobalRotationSilently(childRotation);
    }
}
