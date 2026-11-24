// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

public sealed class CopiedLeg
{
    private readonly struct Link
    {
        public readonly Slot Bone;
        public readonly Slot Child;
        public readonly bool WithThigh;
        // bone's turn relative to the rotation it copies
        public readonly floatQ Offset;

        public Link(Slot bone, Slot child, bool withThigh, floatQ offset)
        {
            Bone = bone;
            Child = child;
            WithThigh = withThigh;
            Offset = offset;
        }
    }

    private readonly List<Link> _links = new();
    private readonly List<Component> _copiers = new();

    public Slot Root { get; private set; } = null!;
    public Slot Foot { get; private set; } = null!;
    public Slot? Ball { get; private set; }

    // both limbs in the copied bones own axes at live scale, refreshed by Measure
    public float3 UpperLocal { get; private set; }
    public float3 LowerLocal { get; private set; }
    public float UpperLength => UpperLocal.Length;
    public float LowerLength => LowerLocal.Length;
    // foot reach from the root with the leg folded to half its bind fold
    public float Reach { get; private set; }
    private const float FoldKept = 0.5f;

    public string Describe() => $"Copied: {Root.SlotName.Value} .. {Foot.SlotName.Value} ({_links.Count} links)";

    // where the leg reads its bones, the slots or the pose an off-slot solve runs on, ie the solvers own readers
    private Func<Slot, float3> _position = static s => s.GlobalPosition;
    private Func<Slot, float3> _scale = static s => s.GlobalScale;
    private Func<Slot, float3> _localPosition = static s => s.LocalPosition.Value;

    internal void ReadThrough(Func<Slot, float3> position, Func<Slot, float3> scale, Func<Slot, float3> localPosition)
    {
        _position = position;
        _scale = scale;
        _localPosition = localPosition;
    }

    // every slot the leg reads or its copiers write
    internal IEnumerable<Slot> Bones
    {
        get
        {
            yield return Root;
            yield return Foot;
            if (Ball != null)
                yield return Ball;
            foreach (var link in _links)
            {
                yield return link.Bone;
                yield return link.Child;
            }
        }
    }

    public bool Alive
    {
        get
        {
            foreach (var link in _links)
                if (link.Bone == null || link.Bone.IsDestroyed || link.Child == null || link.Child.IsDestroyed)
                    return false;
            return Foot != null && !Foot.IsDestroyed;
        }
    }

    // matches a rotation-only copier of the mapped foot under a parent chain of rotation-only copiers of thigh and
    // shin, thigh first
    // a copier that also copies position is a different rig, left alone
    public static CopiedLeg? Detect(Slot? avatar, Slot? thigh, Slot? shin, Slot? foot)
    {
        if (avatar == null || thigh == null || shin == null || foot == null)
            return null;
        var copiers = new Dictionary<Slot, (Component Copier, Slot Source, floatQ Offset)>();
        (Component Copier, Slot Bone)? footCopier = null;
        void Consider(Component copier, Slot source, floatQ offset)
        {
            if (ReferenceEquals(source, foot))
                footCopier ??= (copier, copier.Slot);
            else if (ReferenceEquals(source, thigh) || ReferenceEquals(source, shin))
                copiers.TryAdd(copier.Slot, (copier, source, offset));
        }
        foreach (var copier in OwnParts.Components<CopyGlobalTransform>(avatar))
        {
            if (!copier.Enabled.Value || !copier.CopyRotation.Value || copier.CopyPosition.Value || copier.Slot == null)
                continue;
            if (copier.Source.Target is { } source)
                Consider(copier, source, floatQ.Identity);
        }
        foreach (var constraint in OwnParts.Components<TransformConstraint>(avatar))
        {
            if (constraint.Slot != null && RotationSource(constraint) is { } source)
                Consider(constraint, source, constraint.RotationOffset.Value);
        }
        if (footCopier is not { } footLink)
            return null;

        var chain = new List<(Slot Bone, Component Copier, Slot Source, floatQ Offset)>();
        for (var cursor = footLink.Bone.Parent; cursor != null && copiers.TryGetValue(cursor, out var c); cursor = cursor.Parent)
            chain.Insert(0, (cursor, c.Copier, c.Source, c.Offset));
        if (chain.Count < 2 || !ReferenceEquals(chain[0].Source, thigh))
            return null;
        bool turnsWithShin = false;
        foreach (var entry in chain)
            turnsWithShin |= ReferenceEquals(entry.Source, shin);
        if (!turnsWithShin)
            return null;

        var leg = new CopiedLeg { Root = chain[0].Bone, Foot = footLink.Bone };
        for (int i = 0; i < chain.Count; i++)
        {
            var child = i + 1 < chain.Count ? chain[i + 1].Bone : footLink.Bone;
            leg._links.Add(new Link(chain[i].Bone, child, ReferenceEquals(chain[i].Source, thigh), chain[i].Offset));
            leg._copiers.Add(chain[i].Copier);
        }
        leg._copiers.Add(footLink.Copier);
        foreach (var child in footLink.Bone.Children)
        {
            leg.Ball = child;
            break;
        }
        return leg;
    }

    // source of a constraint that copies only one other bones world rotation
    private static Slot? RotationSource(TransformConstraint constraint)
    {
        if (!constraint.Enabled.Value || constraint.Kind.Value != ConstraintKind.Rotation || constraint.LocalSpace.Value || constraint.FreezeToWorld.Value
            || constraint.Weight.Value < 0.999f
            || !constraint.AffectRotationX.Value || !constraint.AffectRotationY.Value || !constraint.AffectRotationZ.Value)
            return null;
        Slot? source = null;
        for (int i = 0; i < constraint.Sources.Count; i++)
        {
            var entry = constraint.Sources[i];
            if (entry?.Source.Target is not { IsDestroyed: false } live || entry.Weight.Value <= 0f)
                continue;
            if (source != null)
                return null;
            source = live;
        }
        return source;
    }

    // each link's offset to its child in the link's own axes, scaled as drawn
    // copiers never touch positions here so these hold in any rotation pose
    public void Measure()
    {
        MeasureLinks();
        float a = UpperLength, b = LowerLength;
        Reach = a + b;
        if (_bindFold > 0f)
            Reach = MathF.Sqrt(MathF.Max(a * a + b * b + 2f * a * b * MathF.Cos(_bindFold * FoldKept), 0f));
    }

    private float _bindFold;

    // bind fold from the mapped thigh and shin bind rotations
    public void Bind(floatQ thighRotation, floatQ shinRotation)
    {
        var upper = thighRotation * UpperLocal;
        var lower = shinRotation * LowerLocal;
        if (upper.LengthSquared > 1e-12f && lower.LengthSquared > 1e-12f)
            _bindFold = float3.Angle(upper, lower);
        Measure();
    }

    private void MeasureLinks()
    {
        float3 upper = float3.Zero, lower = float3.Zero;
        foreach (var link in _links)
        {
            var s = _scale(link.Bone);
            var p = _localPosition(link.Child);
            var offset = link.Offset * new float3(p.x * s.x, p.y * s.y, p.z * s.z);
            if (link.WithThigh)
                upper += offset;
            else
                lower += offset;
        }
        UpperLocal = upper;
        LowerLocal = lower;
    }

    // toe start, the first bone under the copied foot, for a foot in this pose
    public float3 BallAt(float3 foot, floatQ footRotation)
    {
        if (Ball == null || Ball.IsDestroyed)
            return foot;
        var s = _scale(Foot);
        var p = _localPosition(Ball);
        return foot + footRotation * new float3(p.x * s.x, p.y * s.y, p.z * s.z);
    }

    public float3 FootAt(floatQ thighRotation, floatQ shinRotation)
        => _position(Root) + thighRotation * UpperLocal + shinRotation * LowerLocal;

    // root first, here and not on the copiers turn, else skin trails the solve and a planted foot slips a frame
    public void Copy()
    {
        foreach (var copier in _copiers)
        {
            if (copier != null && !copier.IsDestroyed)
                copier.OnUpdate(0f);
        }
    }
}
