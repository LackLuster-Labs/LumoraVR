// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Touch;

// casts from behind the tip so one ray gives both hover distance and contact depth
// runs after the hand tool at order 0 so a beam probe reads this frames pose and press state -xlinka
[DefaultUpdateOrder(100)]
[ComponentCategory("Interaction/Touch")]
public class FingertipProbe : TouchProbe
{
    public readonly Sync<FingerType> Finger;

    public readonly Sync<bool> TrackRigFingertip;

    // overrides the rig lookup when set
    public readonly SyncRef<Slot> TipSlot;

    // tip position in TipSlot space
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> TipOffset;

    // push direction in TipSlot space. -Z as a bare controller aims down -Z like the beam, +Z pushes the fallback tip
    // back at the wrist -xlinka
    public readonly Sync<float3> TipAxis;

    private Slot? _boneCache;
    private Slot? _behindCache;
    private double _nextBoneSearch;
    private readonly List<ControllerHandVisual> _visualBuffer = new(2);

    // a rig search walks the whole avatar, fine once, wasteful every frame on a rigless avatar like the default hands -xlinka
    private const double BoneSearchInterval = 0.5;

    public FingertipProbe()
    {
        Finger = new Sync<FingerType>(this, FingerType.Index);
        TrackRigFingertip = new Sync<bool>(this, true);
        TipSlot = new SyncRef<Slot>(this);
        TipOffset = new Sync<float3>(this, float3.Zero);
        TipAxis = new Sync<float3>(this, float3.Backward);
    }

    public override TouchProbeKind Kind => TouchProbeKind.Fingertip;

    public override float3 TipPosition
    {
        get
        {
            var anchor = ResolveAnchor();
            return anchor != null ? anchor.LocalPointToGlobal(TipOffset.Value) : float3.Zero;
        }
    }

    public override float3 TipDirection
    {
        get
        {
            var anchor = ResolveAnchor();
            if (anchor == null)
                return float3.Backward;

            // fingertip bones have no reliable forward axis, importers fucking disagree, and hand visual joints are
            // unrotated spheres
            // so use the last SEGMENT's direction, joint behind the tip to the tip -xlinka
            var behind = _behindCache != null && !_behindCache.IsDestroyed ? _behindCache : null;
            if (behind != null && !ReferenceEquals(behind, anchor))
            {
                float3 along = anchor.GlobalPosition - behind.GlobalPosition;
                float length = along.Length;
                if (length > 1e-4f)
                    return along / length;
            }

            float3 axis = anchor.LocalDirectionToGlobal(TipAxis.Value);
            float axisLength = axis.Length;
            return axisLength > 1e-4f ? axis / axisLength : float3.Backward;
        }
    }

    public override void OnStart()
    {
        base.OnStart();
        BindOwnerFromHierarchy();
    }

    protected override bool Sample(out TouchSample sample)
    {
        sample = default;

        var world = World;
        if (world == null)
            return false;

        float maxPenetration = MathF.Max(MaxPenetration.Value, 0.001f);
        float hoverMargin = MathF.Max(HoverMargin.Value, 0f);

        float3 tip = TipPosition;
        float3 direction = TipDirection;

        // ray starts maxPenetration behind the tip and runs hoverMargin past it, so hit distance reads as signed
        // depth
        // anything closer than the back-off is surface the tip already passed -xlinka
        float3 origin = tip - direction * maxPenetration;
        float length = maxPenetration + hoverMargin;

        if (!world.Physics.Raycast(in origin, in direction, length, OwnBodyExclusions(), out var hit, hitTriggers: true))
            return false;

        var target = ResolveTarget(hit.Slot);
        if (target == null)
            return false;

        sample = new TouchSample(target, in hit.Point, in hit.Normal, maxPenetration - hit.Distance);
        return true;
    }

    private Slot? ResolveAnchor()
    {
        var explicitSlot = TipSlot.Target;
        if (explicitSlot != null && !explicitSlot.IsDestroyed)
            return explicitSlot;

        if (TrackRigFingertip.Value)
        {
            var bone = ResolveRigBone();
            if (bone != null)
                return bone;
        }

        return Slot;
    }

    private Slot? ResolveRigBone()
    {
        if (_boneCache != null && !_boneCache.IsDestroyed)
            return _boneCache;

        _boneCache = null;
        _behindCache = null;

        var world = World;
        double now = world?.Time.TotalTime ?? 0.0;
        if (now < _nextBoneSearch)
            return null;
        _nextBoneSearch = now + BoneSearchInterval;

        var side = ResolveSide();
        var tipNode = Finger.Value.ComposeFinger(FingerSegmentType.Tip, side);
        var behindNode = Finger.Value.ComposeFinger(FingerSegmentType.Distal, side);
        var rootSlot = Owner.Target?.Root?.Slot ?? Slot?.ActiveUserRoot?.Slot;

        var rig = OwnParts.Component<HumanoidRig>(rootSlot);
        if (rig != null && !rig.IsDestroyed)
        {
            var bone = rig.TryGetBone(tipNode);
            if (bone != null && !bone.IsDestroyed)
            {
                _boneCache = bone;
                _behindCache = rig.TryGetBone(behindNode) ?? bone.Parent;
                return bone;
            }
        }

        var visual = FindHandVisual(rootSlot);
        if (visual != null)
        {
            var joint = visual.TryGetJointSlot(tipNode);
            if (joint != null)
            {
                _boneCache = joint;
                _behindCache = visual.TryGetJointSlot(behindNode);
                return joint;
            }
        }

        return null;
    }

    // hand visual is EQUIPPED off the hand socket, a sibling subtree of this probe never an ancestor
    // check this probes controller node first since only this hands visual can be there, then a side filtered sweep
    // of the user root -xlinka
    private ControllerHandVisual? FindHandVisual(Slot? rootSlot)
    {
        var side = ResolveSide();

        var near = Slot?.Parent?.GetComponentInChildren<ControllerHandVisual>();
        if (near != null && !near.IsDestroyed && near.HandSide.Value == side)
            return near;

        if (rootSlot == null || rootSlot.IsDestroyed)
            return null;

        _visualBuffer.Clear();
        OwnParts.Components(rootSlot, _visualBuffer);
        for (int i = 0; i < _visualBuffer.Count; i++)
        {
            var candidate = _visualBuffer[i];
            if (candidate != null && !candidate.IsDestroyed && candidate.HandSide.Value == side)
                return candidate;
        }
        return null;
    }

    private Chirality ResolveSide()
        => Hand.Value != Chirality.None ? Hand.Value : Chirality.Right;
}
