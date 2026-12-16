// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components;

// the parts are separate bodies in a row under this slot and not on the bones, so no body sits inside another
// they only exist for the physics engine while its down. joints tie them into one group so one machine simulates
// them all, and every machine places the bones from the parts itself, after the model is animated
// only the host switches. it moves the parts onto the bones and sets Down in the same go, else the pose from the
// last fall shows for a moment - xlinka
[ComponentCategory("Hidden")]
[DefaultUpdateOrder(1900)]
public sealed class Ragdoll : ImplementableComponent
{
    // on = falls over, off = gets up. ignored while the avatar is worn
    public readonly Sync<bool> Limp;

    // total mass, a new value is split over the parts in their current ratio
    [Quantity(typeof(MassKind))]
    public readonly Sync<float> Weight;

    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> GetUpSeconds;

    // gets up where it lies, off puts it back where it stood
    public readonly Sync<bool> StandsWhereItFell;

    public readonly SyncRef<Slot> Model;

    // hips first, parents before children
    [HideInInspector]
    public readonly SyncRefList<RigidBody> Parts;

    [HideInInspector]
    public readonly SyncList<RagdollBone> Bones;

    // the way the model faces, in its own space
    [HideInInspector]
    public readonly Sync<float3> Front;

    // lying down now, written by the host
    [HideInInspector]
    public readonly Sync<bool> Down;

    private readonly FieldDrive<bool> _partsShown;

    public Ragdoll()
    {
        Limp = new Sync<bool>(this, false);
        Weight = new Sync<float>(this, 70f);
        GetUpSeconds = new Sync<float>(this, 0.6f);
        StandsWhereItFell = new Sync<bool>(this, true);
        Model = new SyncRef<Slot>(this);
        Parts = new SyncRefList<RigidBody>(this);
        Bones = new SyncList<RagdollBone>();
        Front = new Sync<float3>(this, float3.Backward);
        Down = new Sync<bool>(this, false);
        _partsShown = new FieldDrive<bool>(this) { LocalValueOnly = true };
    }

    public const string PartsName = "Parts";

    private struct Laid
    {
        public float3 Position;
        public floatQ Rotation;
        // in the bones parent space. Local = where it lay, Written = what was last written here
        public float3 LocalPosition;
        public floatQ LocalRotation;
        public float3 WrittenPosition;
        public floatQ WrittenRotation;
        public bool Known;
    }

    private Laid[] _laid = Array.Empty<Laid>();
    private float3[] _wasAt = Array.Empty<float3>();
    private floatQ[] _wasTurned = Array.Empty<floatQ>();
    private bool _sampled;
    private bool _wasDown;
    private float _rising;
    private float _aboveFloor;
    private bool _sharing;

    // set by the hook while a part has no engine body yet
    public bool PairsWaiting { get; set; }

    public bool IsWorn
    {
        get
        {
            for (var slot = Model.Target ?? Slot; slot != null && !slot.IsRootSlot; slot = slot.Parent)
            {
                if (slot.GetComponent<AvatarForm>() is { IsDestroyed: false, IsEquipped: true })
                    return true;
            }
            return false;
        }
    }

    // a grabbed part is parented to the hand, so walking up its parents wouldnt find the ragdoll
    private static readonly ConditionalWeakTable<RigidBody, Ragdoll> ByPart = new();

    public static Ragdoll? OfPart(Slot? slot)
        => RigidBody.Above(slot) is { } body && ByPart.TryGetValue(body, out var doll) && !doll.IsDestroyed ? doll : null;

    // 1 = just started getting up, 0 = standing or lying
    public float Rising => _rising;

    public override void OnAwake()
    {
        base.OnAwake();
        Down.MarkHostOnly();
    }

    public void Attach(Slot parts) => _partsShown.DriveTarget(parts.ActiveSelf);

    // restores the bones on every machine when its disabled while lying
    public override void OnDisabled()
    {
        base.OnDisabled();
        StandNow();
        if (World?.IsAuthority == true && !IsDestroyed && Down.Value)
            Down.Value = false;
    }

    public override void OnDestroy()
    {
        StandNow();
        base.OnDestroy();
    }

    private void StandNow()
    {
        if (!_wasDown && _rising <= 0f)
            return;
        _wasDown = false;
        _rising = 0f;
        for (int i = 0; i < Bones.Count && i < _laid.Length; i++)
        {
            var bone = Bones[i];
            if (!_laid[i].Known || bone?.Bone.Target is not { IsDestroyed: false } slot)
                continue;
            Write(slot, ref _laid[i], bone.Moves.Value, bone.StandRotation.Value, bone.StandPosition.Value);
            _laid[i].Known = false;
        }
        if (_partsShown.IsLinkValid)
            _partsShown.SetValue(false);
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        // only on the machine that changed it, the others get the synced part masses
        if (ReferenceEquals(member, Weight) && !_sharing && Weight is { IsLoading: false, IsInInitPhase: false }
            && (!Weight.IsDriven || World?.IsAuthority == true))
            ShareWeight();
    }

    private void ShareWeight()
    {
        float wanted = Weight.Value, sum = 0f;
        if (!(wanted > 0f) || !float.IsFinite(wanted))
            return;
        foreach (var part in Parts)
            sum += part is { IsDestroyed: false } ? MathF.Max(0f, part.Mass.Value) : 0f;
        if (!(sum > 0f) || MathF.Abs(sum - wanted) < 1e-3f * wanted)
            return;
        _sharing = true;
        try
        {
            foreach (var part in Parts)
            {
                if (part is { IsDestroyed: false })
                    part.Mass.Value *= wanted / sum;
            }
        }
        finally
        {
            _sharing = false;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Model.Target is not { IsDestroyed: false } || Bones.Count == 0)
            return;
        if (World?.IsAuthority == true)
            Switch(delta);
        if (_partsShown.IsLinkValid)
            _partsShown.SetValue(Down.Value);
        if (Down.Value != _wasDown)
        {
            _wasDown = Down.Value;
            _rising = _wasDown ? 0f : 1f;
            if (_wasDown)
            {
                foreach (var part in Parts)
                {
                    if (part != null)
                        ByPart.AddOrUpdate(part, this);
                }
            }
            else
            {
                FromHere();
                LetGo();
            }
            RunApplyChanges();
        }
        if (Down.Value)
        {
            Lay();
            if (PairsWaiting)
                RunApplyChanges();
        }
        else if (_rising > 0f)
            Rise(delta);
    }

    // parts one or two joints apart overlap, so they dont collide with each other. further
    // apart they do, like a hand on a thigh
    public void PartsApart(List<(RigidBody A, RigidBody B)> into)
    {
        into.Clear();
        int count = Parts.Count;
        var above = new int[count];
        for (int i = 0; i < count; i++)
        {
            above[i] = -1;
            var onto = Parts[i]?.Slot?.GetComponent<PhysicsJoint>()?.Connected;
            for (int k = 0; k < count && onto != null; k++)
            {
                if (ReferenceEquals(Parts[k], onto))
                    above[i] = k;
            }
        }
        for (int a = 0; a < count; a++)
        {
            for (int b = a + 1; b < count; b++)
            {
                bool near = above[a] == b || above[b] == a || (above[a] >= 0 && above[a] == above[b])
                    || (above[a] >= 0 && above[above[a]] == b) || (above[b] >= 0 && above[above[b]] == a);
                if (near && Parts[a] is { IsDestroyed: false } first && Parts[b] is { IsDestroyed: false } second)
                    into.Add((first, second));
            }
        }
    }

    private void Switch(float delta)
    {
        bool want = Limp.Value && Enabled.Value && !IsWorn;
        if (want == Down.Value)
        {
            _sampled = false;
            return;
        }
        if (!want)
        {
            if (StandsWhereItFell.Value && !IsWorn)
                StandHere();
            Gather();
            Down.Value = false;
            return;
        }
        // two looks at the bones a frame apart, so it falls the way it was moving
        if (!_sampled)
        {
            _sampled = true;
            Array.Resize(ref _wasAt, Parts.Count);
            Array.Resize(ref _wasTurned, Parts.Count);
            for (int i = 0; i < Parts.Count; i++)
                PartPose(i, out _wasAt[i], out _wasTurned[i]);
            return;
        }
        _sampled = false;
        Fall(delta);
    }

    private void Fall(float delta)
    {
        foreach (var bone in Bones)
        {
            if (bone.Bone.Target is not { IsDestroyed: false } slot)
                continue;
            Put(bone.StandPosition, slot.LocalPosition.Value);
            Put(bone.StandRotation, slot.LocalRotation.Value);
        }
        var model = Model.Target!;
        _aboveFloor = Floor(model.GlobalPosition + float3.Up * 0.3f, 3f, out float floor) ? System.Math.Clamp(model.GlobalPosition.y - floor, -0.5f, 3f) : 0f;
        for (int i = 0; i < Parts.Count; i++)
        {
            if (Parts[i] is not { IsDestroyed: false, Slot: { } slot } || !PartPose(i, out var at, out var turn))
                continue;
            slot.GlobalPosition = at;
            slot.GlobalRotation = turn;
        }
        Down.Value = true;
        if (_partsShown.IsLinkValid)
            _partsShown.SetValue(true);
        bool moving = delta > 1e-4f && _wasAt.Length == Parts.Count;
        for (int i = 0; i < Parts.Count; i++)
        {
            if (Parts[i] is not { IsDestroyed: false, Slot: { } slot } body)
                continue;
            var linear = float3.Zero;
            var angular = float3.Zero;
            if (moving)
            {
                linear = (slot.GlobalPosition - _wasAt[i]) / delta;
                angular = Spin(_wasTurned[i], slot.GlobalRotation) / delta;
            }
            // past 20 m/s the model was teleported or dragged, dont launch it
            if (linear.LengthSquared > 20f * 20f)
                linear = angular = float3.Zero;
            body.SetVelocities(linear, angular);
        }
    }

    private static void Put<T>(Sync<T> field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field.Value, value))
            field.Value = value;
    }

    private static float3 Spin(in floatQ from, in floatQ to)
    {
        var turn = to * from.Inverse;
        if (turn.w < 0f)
            turn = new floatQ(-turn.x, -turn.y, -turn.z, -turn.w);
        float s = MathF.Sqrt(turn.x * turn.x + turn.y * turn.y + turn.z * turn.z);
        return s < 1e-6f ? float3.Zero : new float3(turn.x, turn.y, turn.z) * (2f * MathF.Atan2(s, turn.w) / s);
    }

    private bool PartPose(int index, out float3 position, out floatQ rotation)
    {
        position = float3.Zero;
        rotation = floatQ.Identity;
        var part = index < Parts.Count ? Parts[index]?.Slot : null;
        if (part == null)
            return false;
        foreach (var bone in Bones)
        {
            if (!ReferenceEquals(bone.From.Target, part) || bone.To.Target != null || bone.Bone.Target is not { IsDestroyed: false } slot)
                continue;
            position = slot.GlobalPosition;
            rotation = (slot.GlobalRotation * bone.Turn.Value.Inverse).Normalized;
            return true;
        }
        position = part.GlobalPosition;
        rotation = part.GlobalRotation;
        return true;
    }

    // a part dropped under another slot has to go back under the parts slot, else it isnt switched off with the rest
    private void Gather()
    {
        if (Slot.FindChild(PartsName, recursive: false) is not { } home)
            return;
        foreach (var part in Parts)
        {
            if (part is { IsDestroyed: false, Slot: { } slot } && !ReferenceEquals(slot.Parent, home)
                && slot.GetComponent<Grabbable>()?.IsGrabbed != true)
                slot.SetParent(home, preserveGlobalTransform: true);
        }
    }

    private void LetGo()
    {
        foreach (var part in Parts)
        {
            if (part is { IsDestroyed: false, Slot: { } slot } && slot.GetComponent<Grabbable>() is { } held)
                held.LetGoHere();
        }
    }

    private void StandHere()
    {
        var model = Model.Target;
        RagdollBone? hips = null;
        foreach (var bone in Bones)
        {
            if (bone.Moves.Value)
            {
                hips = bone;
                break;
            }
        }
        if (model == null || hips?.Bone.Target is not { IsDestroyed: false } slot || hips.From.Target is not { IsDestroyed: false } lies || slot.Parent == null)
            return;
        var stood = slot.Parent.LocalPointToGlobal(hips.StandPosition.Value);
        var faces = Flat(model.GlobalRotation * Front.Value);
        var turned = (lies.GlobalRotation * hips.Turn.Value * (slot.Parent.GlobalRotation * hips.StandRotation.Value).Inverse).Normalized;
        var front = turned * (model.GlobalRotation * Front.Value);
        var up = turned * float3.Up;
        // on its back it gets up towards its feet, on its face towards its head
        var wants = MathF.Abs(front.y) < 0.6f ? Flat(front) : front.y > 0f ? Flat(-up) : Flat(up);
        var yaw = floatQ.Identity;
        if (faces.LengthSquared > 0.5f && wants.LengthSquared > 0.5f)
            yaw = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(float3.Dot(float3.Cross(faces, wants), float3.Up), float3.Dot(faces, wants)));
        var at = lies.GlobalPosition;
        if (!Floor(at + float3.Up * 0.2f, 6f, out float floor))
        {
            floor = at.y;
            foreach (var part in Parts)
            {
                if (part is { IsDestroyed: false, Slot: { } piece })
                    floor = MathF.Min(floor, piece.GlobalPosition.y);
            }
        }
        var root = model.GlobalPosition;
        var middle = yaw * (stood - root);
        model.GlobalRotation = (yaw * model.GlobalRotation).Normalized;
        model.GlobalPosition = new float3(at.x - middle.x, floor + _aboveFloor, at.z - middle.z);
    }

    private static float3 Flat(float3 way)
    {
        way.y = 0f;
        return way.LengthSquared > 1e-6f ? way.Normalized : float3.Zero;
    }

    private bool Floor(float3 from, float reach, out float height)
    {
        height = 0f;
        var model = Model.Target;
        var skip = model != null ? new[] { model } : null;
        if (World?.Physics.Raycast(from, float3.Down, skip, reach) is not { } hit)
            return false;
        height = hit.Point.y;
        return true;
    }

    private void Room()
    {
        if (_laid.Length != Bones.Count)
            _laid = new Laid[Bones.Count];
    }

    private void Lay()
    {
        Room();
        for (int i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            ref var laid = ref _laid[i];
            laid.Known = false;
            if (bone.Bone.Target is not { IsDestroyed: false, Parent: { } parent } slot || bone.From.Target is not { IsDestroyed: false } from)
                continue;
            var rotation = (from.GlobalRotation * bone.Turn.Value).Normalized;
            if (bone.To.Target is { IsDestroyed: false } to)
                rotation = floatQ.Slerp(rotation, (to.GlobalRotation * bone.TurnTo.Value).Normalized, bone.Share.Value);
            laid.Rotation = rotation;
            laid.LocalRotation = parent.GlobalRotationToLocal(rotation).Normalized;
            if (bone.Moves.Value)
            {
                laid.Position = from.GlobalPosition;
                laid.LocalPosition = parent.GlobalPointToLocal(from.GlobalPosition);
            }
            Write(slot, ref laid, bone.Moves.Value, laid.LocalRotation, laid.LocalPosition);
            laid.Known = true;
        }
    }

    // the model has just been moved, rewrite the local poses so the hips stay where they were in the world
    private void FromHere()
    {
        Room();
        for (int i = 0; i < Bones.Count; i++)
        {
            ref var laid = ref _laid[i];
            if (!laid.Known || !Bones[i].Moves.Value || Bones[i].Bone.Target is not { IsDestroyed: false, Parent: { } parent } slot)
                continue;
            laid.LocalRotation = parent.GlobalRotationToLocal(laid.Rotation).Normalized;
            laid.LocalPosition = parent.GlobalPointToLocal(laid.Position);
            Write(slot, ref laid, moves: true, laid.LocalRotation, laid.LocalPosition);
        }
    }

    // local write, every machine works the same pose out from the parts
    private static void Write(Slot slot, ref Laid laid, bool moves, in floatQ rotation, in float3 position)
    {
        slot.LocalRotation.SetDrivenValueLocal(rotation);
        laid.WrittenRotation = slot.LocalRotation.Value;
        if (!moves)
            return;
        slot.LocalPosition.SetDrivenValueLocal(position);
        laid.WrittenPosition = slot.LocalPosition.Value;
    }

    private void Rise(float delta)
    {
        Room();
        float seconds = GetUpSeconds.Value;
        _rising = seconds > 0.01f && float.IsFinite(seconds) ? MathF.Max(0f, _rising - delta / seconds) : 0f;
        float stands = 1f - _rising;
        stands = stands * stands * (3f - 2f * stands);
        for (int i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            ref var laid = ref _laid[i];
            if (bone.Bone.Target is not { IsDestroyed: false } slot)
                continue;
            bool moves = bone.Moves.Value;
            // joined while it was getting up, only the end pose is known
            if (!laid.Known)
            {
                if (_rising <= 0f)
                    Write(slot, ref laid, moves, bone.StandRotation.Value, bone.StandPosition.Value);
                continue;
            }
            // still the value written here last means nothing animates the bone, so use its stand pose
            var turn = slot.LocalRotation.Value;
            var place = slot.LocalPosition.Value;
            if (turn == laid.WrittenRotation)
                turn = bone.StandRotation.Value;
            if (place == laid.WrittenPosition)
                place = bone.StandPosition.Value;
            if (_rising > 0f)
            {
                turn = floatQ.Slerp(laid.LocalRotation, turn, stands);
                place = float3.Lerp(laid.LocalPosition, place, stands);
            }
            Write(slot, ref laid, moves, turn, place);
        }
    }
}
