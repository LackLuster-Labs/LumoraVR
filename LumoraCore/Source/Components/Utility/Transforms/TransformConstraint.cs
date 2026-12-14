// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Rig;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
[DefaultUpdateOrder(RigSchedule.Order)]
public class TransformConstraint : Component, IRigStep
{
    public readonly Sync<ConstraintKind> Kind;

    public readonly Sync<float> Weight;

    public readonly SyncList<ConstraintSource> Sources;

    public readonly Sync<bool> LocalSpace;

    public readonly Sync<bool> FreezeToWorld;

    // local pose at zero weight and for axes left out
    public readonly Sync<float3> RestPosition;
    public readonly Sync<floatQ> RestRotation;
    public readonly Sync<float3> RestScale;

    // Position = added in the parents space. Rotation, Aim, LookAt = turned by after. Scale = multiplied
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> PositionOffset;
    public readonly Sync<floatQ> RotationOffset;
    public readonly Sync<float3> ScaleOffset;

    public readonly Sync<bool> AffectPositionX, AffectPositionY, AffectPositionZ;
    public readonly Sync<bool> AffectRotationX, AffectRotationY, AffectRotationZ;
    public readonly Sync<bool> AffectScaleX, AffectScaleY, AffectScaleZ;

    public readonly Sync<float3> AimAxis;
    public readonly Sync<float3> UpAxis;
    public readonly Sync<ConstraintUp> UpMode;
    public readonly Sync<float3> WorldUp;
    public readonly SyncRef<Slot> UpObject;

    // LookAt only, roll about forward, degrees
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Roll;

    // set up on another object than the one it moves, it only runs while that one is active
    public readonly SyncRef<Slot> Holder;

    // how fully it holds, under its weight. an animated on and off switch lands here, so off hands the bone back to
    // its rest, which an animation may be moving, instead of leaving it where the constraint last put it - xlinka
    public readonly Sync<float> Active;

    // axes left out go to the rest pose, off they keep the slots own value so two constraints can share a slot
    public readonly Sync<bool> RestOtherAxes;

    protected readonly FieldDrive<float3> _position;
    protected readonly FieldDrive<floatQ> _rotation;
    protected readonly FieldDrive<float3> _scale;

    private bool _frozen;
    private float3 _frozenPosition;
    private floatQ _frozenRotation;

    public TransformConstraint()
    {
        Kind = new Sync<ConstraintKind>(this, ConstraintKind.Parent);
        Weight = new Sync<float>(this, 1f);
        Sources = new SyncList<ConstraintSource>();
        LocalSpace = new Sync<bool>(this, false);
        FreezeToWorld = new Sync<bool>(this, false);
        RestPosition = new Sync<float3>(this, float3.Zero);
        RestRotation = new Sync<floatQ>(this, floatQ.Identity);
        RestScale = new Sync<float3>(this, float3.One);
        PositionOffset = new Sync<float3>(this, float3.Zero);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        ScaleOffset = new Sync<float3>(this, float3.One);
        AffectPositionX = new Sync<bool>(this, true);
        AffectPositionY = new Sync<bool>(this, true);
        AffectPositionZ = new Sync<bool>(this, true);
        AffectRotationX = new Sync<bool>(this, true);
        AffectRotationY = new Sync<bool>(this, true);
        AffectRotationZ = new Sync<bool>(this, true);
        AffectScaleX = new Sync<bool>(this, true);
        AffectScaleY = new Sync<bool>(this, true);
        AffectScaleZ = new Sync<bool>(this, true);
        AimAxis = new Sync<float3>(this, new float3(0f, 0f, 1f));
        UpAxis = new Sync<float3>(this, new float3(0f, 1f, 0f));
        UpMode = new Sync<ConstraintUp>(this, ConstraintUp.World);
        WorldUp = new Sync<float3>(this, new float3(0f, 1f, 0f));
        UpObject = new SyncRef<Slot>(this);
        Roll = new Sync<float>(this, 0f);
        Holder = new SyncRef<Slot>(this);
        Active = new Sync<float>(this, 1f);
        RestOtherAxes = new Sync<bool>(this, true);
        _position = new FieldDrive<float3>(this) { LocalValueOnly = true };
        _rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
        _scale = new FieldDrive<float3>(this) { LocalValueOnly = true };
    }

    public ConstraintSource AddSource(Slot source, float weight = 1f)
    {
        var entry = Sources.Add();
        entry.Source.Target = source;
        entry.Weight.Value = weight;
        return entry;
    }

    // runs in its objects rig pass, ordered against the other constraints and solvers by what each reads, so a chain
    // of constrained bones settles in one frame instead of each link lagging a frame behind the one it reads -xlinka
    public override void OnStart()
    {
        base.OnStart();
        ApplyChannels();
        if (World != null)
            RigSchedule.For(World).Add(this);
    }

    public override void OnDestroy()
    {
        if (World != null)
            RigSchedule.For(World).Remove(this);
        base.OnDestroy();
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        if (World != null && IsStarted && member is ISyncRef or ISyncList)
            RigSchedule.For(World).Touch(this);
    }

    public bool RigLive => ShouldRunUpdate && HolderActive;

    public int RigShape
    {
        get
        {
            int mask = FreezeToWorld.Value ? 1 << 31 : 0;
            for (int i = 0; i < Sources.Count && i < 31; i++)
                if (Sources[i]?.Weight.Value > 0f)
                    mask |= 1 << i;
            return mask;
        }
    }

    private bool HolderActive => Holder.Target is not { } holder || !holder.IsDestroyed && holder.IsActive;

    private bool _held = true;

    public void RigLinks(RigLinks links)
    {
        var kind = Kind.Value;
        bool aim = kind is ConstraintKind.Aim or ConstraintKind.LookAt;
        bool local = LocalSpace.Value && !aim && !FreezeToWorld.Value;
        bool position = kind is ConstraintKind.Parent or ConstraintKind.Position or ConstraintKind.Scale
            && (AffectPositionX.Value || AffectPositionY.Value || AffectPositionZ.Value || kind == ConstraintKind.Scale);
        bool rotation = kind is ConstraintKind.Parent or ConstraintKind.Rotation or ConstraintKind.Aim or ConstraintKind.LookAt or ConstraintKind.Scale
            && (AffectRotationX.Value || AffectRotationY.Value || AffectRotationZ.Value || kind == ConstraintKind.Scale);
        if (FreezeToWorld.Value)
            position = rotation = true;
        if (local)
            links.WriteLocal(Slot);
        else if (position && rotation)
            links.Write(Slot);
        else if (position)
            links.WritePosition(Slot);
        else if (rotation)
            links.WriteRotation(Slot);
        if (FreezeToWorld.Value)
            return;
        for (int i = 0; i < Sources.Count; i++)
        {
            if (Sources[i]?.Source.Target is not { } source || Sources[i].Weight.Value <= 0f)
                continue;
            if (local)
                links.ReadLocal(source);
            else if (kind is ConstraintKind.Parent or ConstraintKind.Scale)
                links.Read(source);
            else if (kind is ConstraintKind.Rotation)
                links.ReadRotation(source);
            else
                links.ReadPosition(source);
        }
        if (aim && UpMode.Value == ConstraintUp.ObjectUp)
            links.ReadPosition(UpObject.Target);
        else if (aim && UpMode.Value == ConstraintUp.ObjectRotationUp)
            links.ReadRotation(UpObject.Target);
        if (aim)
            links.ReadPosition(Slot);
    }

    public void RigRest() { }

    public override void OnChanges()
    {
        base.OnChanges();
        ApplyChannels();
    }

    private void ApplyChannels()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        var kind = Kind.Value;
        bool on = Enabled && HolderActive;
        bool frozen = FreezeToWorld.Value;
        // a body bone the body solver poses every frame is written over its pose each frame, not held, holding it
        // would stop the solver posing it and the solver would then build on the moved bone next frame -xlinka
        _bodyBone = on && BodyBone(slot);
        if (_bodyBone)
            on = false;
        _positionVia = SetChannel(_position, on && (frozen || kind is ConstraintKind.Parent or ConstraintKind.Position), slot.LocalPosition);
        _rotationVia = SetChannel(_rotation, on && (frozen || kind is ConstraintKind.Parent or ConstraintKind.Rotation or ConstraintKind.Aim or ConstraintKind.LookAt), slot.LocalRotation);
        _scaleVia = SetChannel(_scale, on && !frozen && kind == ConstraintKind.Scale, slot.LocalScale);
    }

    // a second constraint on the same slot writes through the first ones drive, each touching only its own axes
    private FieldDrive<T>? SetChannel<T>(FieldDrive<T> drive, bool wanted, IField<T> field)
    {
        if (!wanted)
        {
            if (drive.HasTarget)
                drive.ReleaseLink();
            return null;
        }
        if (ReferenceEquals(drive.Target, field))
            return null;
        if ((field as ILinkable)?.ActiveLink is FieldDrive<T> { IsLinkValid: true } held)
        {
            if (held.Parent is TransformConstraint owner && !ReferenceEquals(owner, this) && ReferenceEquals(owner.Slot, Slot))
                return held;
            return null;
        }
        drive.DriveTarget(field);
        return null;
    }

    private bool _bodyBone;

    private static bool BodyBone(Slot slot)
    {
        for (var at = slot.Parent; at != null; at = at.Parent)
            if (at.GetComponent<Lumora.Core.Components.Avatar.HumanoidRig>() is { } rig)
                return rig.GetBoneType(slot) != Lumora.Core.Input.BodyNode.NONE;
        return false;
    }

    private FieldDrive<float3>? _positionVia, _scaleVia;
    private FieldDrive<floatQ>? _rotationVia;

    private static FieldDrive<T>? Live<T>(FieldDrive<T> own, FieldDrive<T>? via)
        => own.IsLinkValid ? own : via is { IsLinkValid: true } ? via : null;

    private bool Writes(ConstraintKind kind, int channel) => channel switch
    {
        0 => FreezeToWorld.Value || kind is ConstraintKind.Parent or ConstraintKind.Position,
        1 => FreezeToWorld.Value || kind is ConstraintKind.Parent or ConstraintKind.Rotation or ConstraintKind.Aim or ConstraintKind.LookAt,
        _ => !FreezeToWorld.Value && kind == ConstraintKind.Scale,
    };

    private void PutPosition(float3 value)
    {
        if (Live(_position, _positionVia) is { } drive)
            drive.SetValue(value);
        else if (_bodyBone && Writes(Kind.Value, 0))
            Slot.LocalPosition.SetValueSilently(value, change: true);
    }

    private void PutRotation(floatQ value)
    {
        if (Live(_rotation, _rotationVia) is { } drive)
            drive.SetValue(value);
        else if (_bodyBone && Writes(Kind.Value, 1))
            Slot.LocalRotation.SetValueSilently(value, change: true);
    }

    private void PutScale(float3 value)
    {
        if (Live(_scale, _scaleVia) is { } drive)
            drive.SetValue(value);
        else if (_bodyBone && Writes(Kind.Value, 2))
            Slot.LocalScale.SetValueSilently(value, change: true);
    }

    private bool HasPosition => Live(_position, _positionVia) != null || _bodyBone && Writes(Kind.Value, 0);
    private bool HasRotation => Live(_rotation, _rotationVia) != null || _bodyBone && Writes(Kind.Value, 1);
    private bool HasScale => Live(_scale, _scaleVia) != null || _bodyBone && Writes(Kind.Value, 2);

    private bool LostVia => _positionVia is { IsLinkValid: false } || _rotationVia is { IsLinkValid: false } || _scaleVia is { IsLinkValid: false };

    public override void OnUpdate(float delta)
    {
        // an off holder lets go of the slot so whatever else poses it can, the drives come back when it turns on
        bool held = HolderActive;
        // the body rig can turn up after the constraint started, an import or an equip, so look again now and then
        if (World?.Time is { } time && (time.UpdateIndex + (ulong)(ReferenceID.RawValue & 127)) % 128 == 0
            && Enabled && held && BodyBone(Slot) != _bodyBone)
            _held = !held;
        if (held != _held || LostVia)
        {
            _held = held;
            ApplyChannels();
        }
        if (World != null)
            RigSchedule.For(World).Pulse(this, UpdateOrder);
    }

    public void RigStep(float delta)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        var parent = slot.Parent;

        if (FreezeToWorld.Value)
        {
            if (!_frozen)
            {
                ApplyChannels();
                _frozenPosition = slot.GlobalPosition;
                _frozenRotation = slot.GlobalRotation;
                _frozen = true;
            }
            if (HasPosition)
                PutPosition(parent != null ? parent.GlobalPointToLocal(_frozenPosition) : _frozenPosition);
            if (HasRotation)
                PutRotation(parent != null ? parent.GlobalRotationToLocal(_frozenRotation) : _frozenRotation);
            return;
        }
        if (_frozen)
        {
            _frozen = false;
            ApplyChannels();
        }

        var kind = Kind.Value;
        float master = System.Math.Clamp(Weight.Value, 0f, 1f) * System.Math.Clamp(Active.Value, 0f, 1f);
        bool local = LocalSpace.Value;

        float total = 0f;
        for (int i = 0; i < Sources.Count; i++)
        {
            var entry = Sources[i];
            if (entry?.Source.Target is { IsDestroyed: false } && entry.Weight.Value > 0f)
                total += entry.Weight.Value;
        }
        bool follow = total > 1e-6f;

        bool restOthers = RestOtherAxes.Value;
        if (HasPosition)
        {
            var rest = RestPosition.Value;
            var now = restOthers ? rest : slot.LocalPosition.Value;
            var target = follow ? SolvePosition(kind, local, parent, total) : rest;
            PutPosition(new float3(
                AffectPositionX.Value ? Lerp(rest.x, target.x, master) : now.x,
                AffectPositionY.Value ? Lerp(rest.y, target.y, master) : now.y,
                AffectPositionZ.Value ? Lerp(rest.z, target.z, master) : now.z));
        }

        if (HasRotation)
        {
            var rest = RestRotation.Value;
            var target = follow ? SolveRotation(kind, local, slot, parent, total) : rest;
            PutRotation(BlendRotation(rest, target, master, restOthers ? rest : slot.LocalRotation.Value));
        }

        if (HasScale)
        {
            var rest = RestScale.Value;
            var now = restOthers ? rest : slot.LocalScale.Value;
            var target = follow ? SolveScale(local, parent, total) : rest;
            PutScale(new float3(
                AffectScaleX.Value ? Lerp(rest.x, target.x, master) : now.x,
                AffectScaleY.Value ? Lerp(rest.y, target.y, master) : now.y,
                AffectScaleZ.Value ? Lerp(rest.z, target.z, master) : now.z));
        }
    }

    // blended, parent space
    private float3 SolvePosition(ConstraintKind kind, bool local, Slot? parent, float total)
    {
        var sum = float3.Zero;
        for (int i = 0; i < Sources.Count; i++)
        {
            var entry = Sources[i];
            if (entry?.Source.Target is not { IsDestroyed: false } source || entry.Weight.Value <= 0f)
                continue;
            float3 point;
            if (kind == ConstraintKind.Parent)
            {
                var offset = entry.PositionOffset.Value;
                point = local
                    ? source.LocalPosition.Value + source.LocalRotation.Value * (source.LocalScale.Value * offset)
                    : source.LocalPointToGlobal(offset);
            }
            else
            {
                point = local ? source.LocalPosition.Value : source.GlobalPosition;
            }
            sum += point * entry.Weight.Value;
        }
        var blended = sum / total;
        if (!local && parent != null)
            blended = parent.GlobalPointToLocal(blended);
        if (kind == ConstraintKind.Position)
            blended += PositionOffset.Value;
        return blended;
    }

    // blended, parent space
    private floatQ SolveRotation(ConstraintKind kind, bool local, Slot slot, Slot? parent, float total)
    {
        floatQ world;
        if (kind is ConstraintKind.Aim or ConstraintKind.LookAt)
        {
            var sum = float3.Zero;
            for (int i = 0; i < Sources.Count; i++)
            {
                var entry = Sources[i];
                if (entry?.Source.Target is { IsDestroyed: false } source && entry.Weight.Value > 0f)
                    sum += source.GlobalPosition * entry.Weight.Value;
            }
            var forward = sum / total - slot.GlobalPosition;
            if (forward.LengthSquared < 1e-12f)
                return slot.LocalRotation.Value;
            bool lookAt = kind == ConstraintKind.LookAt;
            var aim = lookAt ? new float3(0f, 0f, 1f) : AimAxis.Value;
            var up = lookAt ? new float3(0f, 1f, 0f) : UpAxis.Value;
            world = AimRotation(aim, up, forward.Normalized, Up(slot));
            if (lookAt && Roll.Value != 0f)
                world = floatQ.AxisAngle(forward.Normalized, Roll.Value * (MathF.PI / 180f)) * world;
            world *= RotationOffset.Value;
            return parent != null ? parent.GlobalRotationToLocal(world) : world;
        }

        var accumulated = new floatQ(0f, 0f, 0f, 0f);
        floatQ? first = null;
        for (int i = 0; i < Sources.Count; i++)
        {
            var entry = Sources[i];
            if (entry?.Source.Target is not { IsDestroyed: false } source || entry.Weight.Value <= 0f)
                continue;
            var rotation = local ? source.LocalRotation.Value : source.GlobalRotation;
            if (kind == ConstraintKind.Parent)
                rotation *= entry.RotationOffset.Value;
            first ??= rotation;
            // opposite-hemisphere quats are the same turn, flip to one side before adding
            float w = floatQ.Dot(first.Value, rotation) < 0f ? -entry.Weight.Value : entry.Weight.Value;
            accumulated = new floatQ(accumulated.x + rotation.x * w, accumulated.y + rotation.y * w,
                accumulated.z + rotation.z * w, accumulated.w + rotation.w * w);
        }
        world = accumulated.Normalized;
        if (kind == ConstraintKind.Rotation)
            world *= RotationOffset.Value;
        if (local || parent == null)
            return world;
        return parent.GlobalRotationToLocal(world);
    }

    private float3 SolveScale(bool local, Slot? parent, float total)
    {
        var sum = float3.Zero;
        for (int i = 0; i < Sources.Count; i++)
        {
            var entry = Sources[i];
            if (entry?.Source.Target is { IsDestroyed: false } source && entry.Weight.Value > 0f)
                sum += (local ? source.LocalScale.Value : source.GlobalScale) * entry.Weight.Value;
        }
        var blended = sum / total;
        if (!local && parent != null)
            blended = parent.GlobalScaleToLocal(blended);
        return blended * ScaleOffset.Value;
    }

    private float3? Up(Slot slot)
    {
        var target = UpObject.Target;
        switch (UpMode.Value)
        {
            case ConstraintUp.None:
                return null;
            case ConstraintUp.ObjectUp when target is { IsDestroyed: false }:
                var toward = target.GlobalPosition - slot.GlobalPosition;
                return toward.LengthSquared > 1e-12f ? toward.Normalized : new float3(0f, 1f, 0f);
            case ConstraintUp.ObjectRotationUp when target is { IsDestroyed: false }:
                return target.GlobalRotation * WorldUp.Value;
            case ConstraintUp.Vector:
                return WorldUp.Value;
            default:
                return new float3(0f, 1f, 0f);
        }
    }

    // up along the aim axis decides nothing and the twist comes from rounding noise, spinning a spine rig
    // such an up is replaced by the axis the turn from +Z onto the aim axis carries +Y to -xlinka
    internal static floatQ AimRotation(float3 aim, float3 up, float3 forward, float3? wantedUp)
    {
        aim = aim.Normalized;
        if (float3.Cross(aim, up.Normalized).LengthSquared < 1e-8f)
            up = FromTo(new float3(0f, 0f, 1f), aim) * new float3(0f, 1f, 0f);
        var turn = FromTo(aim, forward);
        if (wantedUp is not { } wanted)
            return turn;
        var have = turn * up;
        have -= forward * float3.Dot(have, forward);
        wanted -= forward * float3.Dot(wanted, forward);
        if (have.LengthSquared < 1e-10f || wanted.LengthSquared < 1e-10f)
            return turn;
        have = have.Normalized;
        wanted = wanted.Normalized;
        float angle = MathF.Atan2(float3.Dot(float3.Cross(have, wanted), forward), float3.Dot(have, wanted));
        return floatQ.AxisAngle(forward, angle) * turn;
    }

    private static floatQ FromTo(float3 from, float3 to)
    {
        float d = System.Math.Clamp(float3.Dot(from, to), -1f, 1f);
        if (d > 0.999999f)
            return floatQ.Identity;
        if (d < -0.999999f)
        {
            var side = MathF.Abs(from.x) < 0.9f ? new float3(1f, 0f, 0f) : new float3(0f, 1f, 0f);
            return floatQ.AxisAngle(float3.Cross(from, side).Normalized, MathF.PI);
        }
        return floatQ.AxisAngle(float3.Cross(from, to).Normalized, MathF.Acos(d));
    }

    private floatQ BlendRotation(floatQ rest, floatQ target, float weight, floatQ now)
    {
        bool x = AffectRotationX.Value, y = AffectRotationY.Value, z = AffectRotationZ.Value;
        if (x && y && z)
            return floatQ.Slerp(rest, target, weight);
        if (!x && !y && !z)
            return now;
        // per axis, both poses decomposed into the same Y-X-Z angles
        var a = Angles(now);
        var b = Angles(floatQ.Slerp(rest, target, weight));
        return FromAngles(new float3(x ? b.x : a.x, y ? b.y : a.y, z ? b.z : a.z));
    }

    private static float3 Angles(floatQ q)
    {
        float m02 = 2f * (q.x * q.z + q.w * q.y);
        float m22 = 1f - 2f * (q.x * q.x + q.y * q.y);
        float m12 = 2f * (q.y * q.z - q.w * q.x);
        float m10 = 2f * (q.x * q.y + q.w * q.z);
        float m11 = 1f - 2f * (q.x * q.x + q.z * q.z);
        return new float3(MathF.Asin(System.Math.Clamp(-m12, -1f, 1f)), MathF.Atan2(m02, m22), MathF.Atan2(m10, m11));
    }

    private static floatQ FromAngles(float3 angles)
        => floatQ.AxisAngle(new float3(0f, 1f, 0f), angles.y)
         * floatQ.AxisAngle(new float3(1f, 0f, 0f), angles.x)
         * floatQ.AxisAngle(new float3(0f, 0f, 1f), angles.z);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
