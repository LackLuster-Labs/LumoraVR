// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Interaction;

// edits an items hand poses with a ghost hand that can be grabbed, pulled and closed on it. local slots only,
// other users never see the hand or the panel - xlinka
[ComponentCategory("Hidden")]
public sealed partial class GrabPoseEditor : Component
{
    private const string SlotName = "Hand Pose Editor";
    private const double CopyAfter = 3.0;
    // seconds for one blend from the first step to the last and back
    private const double PlaySeconds = 2.4;
    private const float HandReach = 0.2f;

    private static GrabPoseEditor? _current;

    private GrabPoses? _item;
    private GrabPoseGroup? _group;
    private int _at;
    private int _holdAt;
    private Chirality _side = Chirality.Right;
    private GhostHand? _ghost;
    private readonly GrabPoseMath.Shape _shape = new();
    private bool _playing;
    private double _playFrom;
    private GrabPoseMirror? _peek;
    private double _copyAt = double.NaN;
    private LocaleText _said;
    private double _saidUntil;
    private bool _ending;

    public static GrabPoseEditor? Current => _current is { IsDestroyed: false, _ending: false } editor ? editor : null;

    public GrabPoses? Item => _item;
    public GrabPoseGroup? Group => _group is { IsDestroyed: false } ? _group : null;
    public int At => _at;
    public Chirality Side => _side;
    public bool Playing => _playing;
    public bool Copying => !double.IsNaN(_copyAt);
    internal GhostHand? Ghost => _ghost;

    // the hold, or a step when a group is open. a method because a property of a synced type would
    // show up as a member of this component
    public GrabPose? Chosen()
    {
        var list = Listed();
        return list != null && _at >= 0 && _at < list.Count ? list[_at] : null;
    }

    public SyncList<GrabPose>? Listed() => Group is { } group ? group.Steps : _item is { IsDestroyed: false } item ? item.Poses : null;

    private GrabPose? Hold() => _item?.PoseAt(_holdAt) ?? _item?.PoseAt(0);

    private double Now => World?.Time.TotalTime ?? 0.0;

    private bool InHeadset => Engine.Current?.InputInterface?.IsVRActive == true;

    private UserRoot? Me => World?.LocalUser?.Root is { IsDestroyed: false } root ? root : null;

    private float Size => MathF.Max(Me?.GlobalScale ?? 1f, 1e-3f);

    public static bool MayEdit(GrabPoses? poses, out LocaleText why)
    {
        why = GrabPoseLocale.Refused;
        if (poses is not { IsDestroyed: false, World: { AllowsWorldEditing: true } world } || poses.Slot is not { IsDestroyed: false } slot)
            return false;
        if (ImmutableComponent.IsProtected(slot) || ItemSeals.RefusesHere(slot, SealRule.Inspect, inside: true))
        {
            why = GrabPoseLocale.Sealed;
            return false;
        }
        return poses.Poses.IsWriteAllowedQuietly();
    }

    public static GrabPoseEditor? Begin(GrabPoses poses)
    {
        if (!MayEdit(poses, out var why))
        {
            if (poses?.World is { } refused)
                ToolNotice.Say(refused, GrabPoseLocale.Title.Resolve(), why.Resolve());
            return null;
        }
        if (Current is { } open)
        {
            if (ReferenceEquals(open._item, poses) && ReferenceEquals(open.World, poses.World))
                return open;
            open.End();
        }
        var slot = poses.World!.RootSlot.AddLocalSlot(SlotName);
        slot.Persistent.Value = false;
        var editor = slot.AttachComponent<GrabPoseEditor>();
        editor.Open(poses);
        return editor;
    }

    private void Open(GrabPoses poses)
    {
        _current = this;
        _item = poses;
        _side = World!.LocalUser?.PrimaryHand.Value == Chirality.Left ? Chirality.Left : Chirality.Right;
        if (Hold() is { } first && !first.Fits(_side))
            _side = first.MadeFor;
        var ghost = Slot.AddSlot("Ghost");
        _ghost = new GhostHand(ghost);
        BuildPanel();
        Show();
    }

    public void End()
    {
        if (_ending)
            return;
        _ending = true;
        if (ReferenceEquals(_current, this))
            _current = null;
        _ghost?.Destroy();
        _ghost = null;
        World?.RunSynchronously(() =>
        {
            if (Slot is { IsDestroyed: false } slot)
                slot.Destroy();
        });
    }

    public override void OnDestroy()
    {
        _ending = true;
        _ghost?.Destroy();
        _ghost = null;
        if (ReferenceEquals(_current, this))
            _current = null;
        base.OnDestroy();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_ending)
            return;
        if (_item is not { IsDestroyed: false, Slot: { IsDestroyed: false } slot } || UndoGraveyard.Holds(slot) || Me == null)
        {
            End();
            return;
        }
        if (_group is { IsDestroyed: true })
        {
            _group = null;
            _at = _holdAt;
        }
        // an undo or another builder can take the pose away under us
        if (Listed() is { } list && _at >= list.Count)
            _at = System.Math.Max(list.Count - 1, 0);
        if (Group == null)
            _holdAt = _at;
        if (Chosen() is { } pose && !pose.Fits(_side))
            _side = pose.MadeFor;

        Carry();
        if (Copying && Now >= _copyAt)
            CopyNow();
        Show();
        RefreshPanel();
    }

    private void Show()
    {
        if (_ghost == null || _item is not { IsDestroyed: false } item)
            return;
        var pose = Chosen();
        if (pose == null && (Group == null || Hold() == null))
        {
            _ghost.Show(false);
            return;
        }
        _ghost.Show(true);
        // hovering a mirror option previews the mirrored hand
        var side = _side;
        bool peeks = _peek != null && _held == null && pose is { Hand: { Value: GrabPoseSide.Both } };
        if (peeks)
            side = pose!.MadeFor == Chirality.Right ? Chirality.Left : Chirality.Right;
        if (Group is { } group)
        {
            int steps = group.Steps.Count;
            float at = steps > 1 ? _at / (steps - 1f) : 0f;
            if (_playing && steps > 1)
            {
                double turn = (Now - _playFrom) / PlaySeconds;
                at = 0.5f - 0.5f * MathF.Cos((float)(turn * System.Math.PI * 2.0));
            }
            _shape.TakeStep(Hold(), group, at, side);
        }
        else
            _shape.TakeStep(pose, null, 0f, side);
        if (peeks && pose!.PlacesHand.Value)
            _shape.Place = GrabPoseMath.Flip(GrabPoseMath.PlaceOf(pose, pose.MadeFor), _peek!.Value);
        for (int i = 0; i < HandPoseHelper.Fingers.Length; i++)
        {
            var type = HandPoseHelper.Fingers[i];
            if ((_shape.Fingers & 1 << (int)type) == 0)
                GrabPoseMath.Write(type == FingerType.Thumb ? new float3(5f, 15f, 10f) : new float3(14f, 16f, 10f), type == FingerType.Thumb ? 15f : 0f, 0f, type, side, _shape.Joints);
        }
        // in a group only the fingers this step poses get a handle, the palm only when the step places the hand
        int fingers = _shape.Fingers;
        int handles = fingers;
        bool palm = _shape.PlacesHand;
        if (Group != null && pose != null)
        {
            handles = 0;
            foreach (var type in HandPoseHelper.Fingers)
                if (pose.Finger(type).Posed.Value)
                    handles |= 1 << (int)type;
            palm = pose.PlacesHand.Value;
        }
        _ghost.Pose(side, Placed(_shape.Place), _shape.Joints, fingers, _playing || peeks ? 0 : handles, palm, Size);
        ShowRail(peeks ? null : pose, item.Slot);
    }

    private void ShowRail(GrabPose? pose, Slot slot)
    {
        if (pose == null || Group != null)
        {
            _ghost!.Rail(false, float3.Zero, float3.Zero, 1f);
            return;
        }
        var rail = new GrabPoseMath.Rail(pose, _side);
        if (!rail.Slides)
        {
            _ghost!.Rail(false, float3.Zero, float3.Zero, 1f);
            return;
        }
        float middle = float3.Dot(_shape.Place.Position - rail.Centre, rail.Axis);
        // only turning, still draw a short rail so the axis shows
        float least = rail.Max > rail.Min ? rail.Min : -0.05f, most = rail.Max > rail.Min ? rail.Max : 0.05f;
        _ghost!.Rail(true, slot.LocalPointToGlobal(rail.Centre + rail.Axis * (middle + least)),
            slot.LocalPointToGlobal(rail.Centre + rail.Axis * (middle + most)), Size);
    }

    private GrabPoseMath.Place Placed(in GrabPoseMath.Place local)
    {
        var slot = _item!.Slot;
        return new GrabPoseMath.Place(slot.LocalPointToGlobal(local.Position), (slot.GlobalRotation * local.Rotation).Normalized);
    }

    private static void Put(GrabPose pose, Slot slot, in GrabPoseMath.Place world, Chirality side)
    {
        var local = new GrabPoseMath.Place(slot.GlobalPointToLocal(world.Position), slot.GlobalRotationToLocal(world.Rotation).Normalized);
        if (side != pose.MadeFor)
            local = GrabPoseMath.Flip(in local, pose.MirrorAcross.Value);
        if ((pose.Position.Value - local.Position).LengthSquared > 1e-10f)
            pose.Position.Value = local.Position;
        if (GrabPoseMath.Angle(pose.Rotation.Value, local.Rotation) > 0.05f)
            pose.Rotation.Value = local.Rotation;
    }

    private GrabPoseMath.Place WorldPlace() => Placed(_shape.Place);

    private GhostHand.Handle? _held;
    private FingerType _heldFinger;
    private object?[]? _before;
    private GrabPose? _beforeOf;
    private floatQ _heldTurn = floatQ.Identity;
    private floatQ _handTurn = floatQ.Identity;
    private bool _turning;

    private void Carry()
    {
        if (_ghost == null || Chosen() is not { } pose || _playing)
            return;
        GhostHand.Handle? now = null;
        var finger = FingerType.Thumb;
        if (_ghost.Palm.Grab.IsGrabbed)
            now = _ghost.Palm;
        foreach (var type in HandPoseHelper.Fingers)
        {
            if (_ghost.TipOf(type).Grab.IsGrabbed)
            {
                now = _ghost.TipOf(type);
                finger = type;
            }
        }
        if (!ReferenceEquals(now, _held) || now != null && finger != _heldFinger)
        {
            if (_held != null)
            {
                _held.Held = false;
                Commit(ReferenceEquals(_held, _ghost.Palm) ? GrabPoseLocale.StepMove : GrabPoseLocale.StepFinger);
            }
            _held = now;
            _heldFinger = finger;
            if (now == null)
                return;
            now.Held = true;
            // the drag is undone as a pose edit, the handle needs no move undo of its own
            now.Grab.SuppressMoveUndo();
            _turning = false;
            _heldTurn = WorldPlace().Rotation;
            Keep(pose);
        }
        if (_held == null)
            return;
        Try(() =>
        {
            var slot = _item!.Slot;
            if (ReferenceEquals(_held, _ghost.Palm))
            {
                var at = _held.Slot.GlobalPosition;
                // a desktop carry swings the handle with the view, so it only turns while the turn key is held
                bool turn = TurningHeld();
                if (turn && !_turning)
                    _handTurn = (_held.Slot.GlobalRotation.Inverse * _heldTurn).Normalized;
                _turning = turn;
                if (turn)
                    _heldTurn = (_held.Slot.GlobalRotation * _handTurn).Normalized;
                Put(pose, slot, new GrabPoseMath.Place(at, _heldTurn), _side);
            }
            else
            {
                var fingers = new GripFingers(_side, WorldPlace(), Size);
                var own = pose.Finger(_heldFinger);
                fingers.Reach(_heldFinger, _held.Slot.GlobalPosition, own.Spread.Value, out var bend, out float spread);
                if ((own.Bend.Value - bend).LengthSquared > 1e-3f)
                    own.Bend.Value = bend;
                if (MathF.Abs(own.Spread.Value - spread) > 0.02f)
                    own.Spread.Value = spread;
            }
        });
    }

    private static bool TurningHeld()
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
            return false;
        if (input.IsVRActive)
            return true;
        return input.Actions is { } actions
            && (actions.Interaction(Chirality.Right).HoldFreeze.Held || actions.Interaction(Chirality.Left).HoldFreeze.Held);
    }

    // one undo step per press or drag

    private void Keep(GrabPose pose)
    {
        _before = GrabPoseUndo.Read(pose);
        _beforeOf = pose;
    }

    private void Commit(LocaleText what)
    {
        var before = _before;
        _before = null;
        if (before != null && _beforeOf is { IsDestroyed: false } pose)
            Record(GrabPoseUndo.Values(this, what, pose, before));
    }

    private void Record(GrabPoseUndo? step)
    {
        if (step != null)
            History?.Record(step);
    }

    private UndoManager? History => UndoManager.ForLocalUser(World);

    private bool Try(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            ToolNotice.Say(World, GrabPoseLocale.Title.Resolve(), GrabPoseLocale.Refused.Resolve());
            End();
            return false;
        }
    }

    private void Change(LocaleText what, Action<GrabPose> write)
    {
        if (_ending || Chosen() is not { } pose)
            return;
        // a handle still held in the other hand gets its own undo step first
        if (_before != null)
            Commit(GrabPoseLocale.StepMove);
        Keep(pose);
        if (Try(() => write(pose)))
            Commit(what);
        if (_held != null && !_ending)
            Keep(pose);
    }

    public bool CanUndo => History?.CurrentBatch is GrabPoseUndo step && ReferenceEquals(step.Editor, this);

    public void Undo()
    {
        if (CanUndo)
            History!.Undo();
    }

    public void Select(GrabPoseGroup? group, int at)
    {
        if (_ending)
            return;
        bool left = !ReferenceEquals(group, _group);
        _group = group;
        _playing = false;
        _at = System.Math.Clamp(at, 0, System.Math.Max((Listed()?.Count ?? 1) - 1, 0));
        if (group == null)
            _holdAt = _at;
        if (left)
            Hush();
        if (Chosen() is { } pose && !pose.Fits(_side))
            _side = pose.MadeFor;
    }

    public void BackToHold() => Select(null, _holdAt);

    public void AddPose()
    {
        if (_ending || Listed() is not { } list || _item is not { } item)
            return;
        var from = Chosen();
        GrabPose? added = null;
        Try(() =>
        {
            var pose = added = list.Add();
            if (from != null)
                Copy(from, pose);
            else if (Group != null)
                StartStep(pose);
            else
                Put(pose, item.Slot, Starter(item.Slot), pose.MadeFor);
        });
        if (added == null || _ending)
            return;
        _at = list.Count - 1;
        _playing = false;
        Record(GrabPoseUndo.Added(this, GrabPoseLocale.StepNew, added));
        Hush();
    }

    private static void Copy(GrabPose from, GrabPose to)
    {
        using var theirs = from.Fields().GetEnumerator();
        foreach (var field in to.Fields())
        {
            if (!theirs.MoveNext())
                return;
            if (!ReferenceEquals(field, to.Label) && !Equals(field.BoxedValue, theirs.Current.BoxedValue))
                field.BoxedValue = theirs.Current.BoxedValue!;
        }
    }

    private void StartStep(GrabPose step, bool closed = true)
    {
        if (Hold() is { } hold)
            Copy(hold, step);
        step.PlacesHand.Value = false;
        foreach (var type in HandPoseHelper.Fingers)
            step.Finger(type).Posed.Value = type == FingerType.Index;
        var bend = step.Index.Bend.Value;
        if (bend.x + bend.y + bend.z < 40f)
            bend = new float3(25f, 45f, 20f);
        step.Index.Bend.Value = closed ? bend : bend * 0.5f;
    }

    public void DeletePose()
    {
        if (_ending || Listed() is not { } list || Chosen() is not { } pose)
            return;
        Try(() => Record(GrabPoseUndo.Removed(this, GrabPoseLocale.StepDelete, pose)));
        _at = System.Math.Clamp(_at, 0, System.Math.Max(list.Count - 1, 0));
    }

    public void AddGroup(GrabPoseFollow follows)
    {
        if (_ending || _item is not { } item)
            return;
        GrabPoseGroup? made = null;
        Try(() =>
        {
            made = item.Slot.AttachComponent<GrabPoseGroup>();
            made.Follows.Value = follows;
            StartStep(made.Steps.Add(), closed: false);
            StartStep(made.Steps.Add());
        });
        if (made is not { IsDestroyed: false } || _ending)
            return;
        Record(GrabPoseUndo.Added(this, GrabPoseLocale.StepGroup, made));
        Select(made, 0);
    }

    public void DeleteGroup()
    {
        if (_ending || Group is not { } group)
            return;
        BackToHold();
        Try(() => Record(GrabPoseUndo.Removed(this, GrabPoseLocale.StepNoGroup, group)));
    }

    public void Follow(GrabPoseFollow follows)
    {
        if (_ending || Group is not { } group || group.Follows.Value == follows)
            return;
        var before = group.Follows.Value;
        if (Try(() => group.Follows.Value = follows))
            Record(GrabPoseUndo.Followed(this, GrabPoseLocale.StepFollow, group, before));
    }

    public void Play()
    {
        _playing = !_playing && Group is { Steps.Count: > 1 };
        _playFrom = Now;
    }

    // mirrors the numbers when the side changes, so the shown hand stays where it is
    public void MakeFor(GrabPoseSide side) => Change(GrabPoseLocale.StepChange, pose =>
    {
        var was = pose.MadeFor;
        var place = GrabPoseMath.PlaceOf(pose, was);
        pose.Hand.Value = side;
        if (pose.MadeFor == was)
            return;
        place = GrabPoseMath.Flip(in place, pose.MirrorAcross.Value);
        pose.Position.Value = place.Position;
        pose.Rotation.Value = place.Rotation;
        _side = pose.MadeFor;
    });

    public void ShowSide(Chirality side)
    {
        if (Chosen()?.Fits(side) == true)
            _side = side;
    }

    public void MirrorBy(GrabPoseMirror across) => Change(GrabPoseLocale.StepChange, pose =>
    {
        pose.MirrorAcross.Value = across;
        _side = pose.MadeFor == Chirality.Right ? Chirality.Left : Chirality.Right;
    });

    public void ToggleFinger(FingerType type) => Change(GrabPoseLocale.StepChange, pose => pose.Finger(type).Posed.Value = !pose.Finger(type).Posed.Value);

    public void ToggleHand() => Change(GrabPoseLocale.StepChange, pose => pose.PlacesHand.Value = !pose.PlacesHand.Value);

    public void OpenHand()
    {
        Change(GrabPoseLocale.StepOpen, pose =>
        {
            foreach (var type in HandPoseHelper.Fingers)
            {
                var finger = pose.Finger(type);
                if (!finger.Posed.Value)
                    continue;
                finger.Bend.Value = float3.Zero;
                finger.Twist.Value = 0f;
                finger.Spread.Value = type == FingerType.Thumb ? 20f : 0f;
            }
        });
        Hush();
    }

    public void CloseFingers()
    {
        if (_ending || Chosen() is not { } pose || _item is not { } item)
            return;
        Show();
        var world = WorldPlace();
        float size = Size;
        var palm = world.Position;
        var surface = GripSurface.Near(item.Slot, palm, HandReach * size);
        int touching = 0, asked = 0;
        Change(GrabPoseLocale.StepClose, p =>
        {
            var fingers = new GripFingers(_side, in world, size);
            foreach (var type in HandPoseHelper.Fingers)
            {
                var finger = p.Finger(type);
                if (!finger.Posed.Value)
                    continue;
                asked++;
                bool touched;
                float3 bend;
                float spread = finger.Spread.Value;
                if (type == FingerType.Thumb)
                    touched = fingers.CloseThumb(surface, spread, finger.Twist.Value, out bend, out spread);
                else
                    touched = fingers.Close(surface, type, spread, finger.Twist.Value, out bend);
                if (!touched)
                    continue;
                touching++;
                finger.Bend.Value = bend;
                finger.Spread.Value = spread;
            }
        });
        Say(touching > 0 ? GrabPoseLocale.Touching(touching, asked) : GrabPoseLocale.NothingNear);
    }

    public void CopyMine()
    {
        if (Copying)
        {
            _copyAt = double.NaN;
            Hush();
            return;
        }
        if (!InHeadset)
        {
            Say(GrabPoseLocale.NeedsHeadset);
            return;
        }
        _copyAt = Now + CopyAfter;
    }

    private void CopyNow()
    {
        _copyAt = double.NaN;
        if (Me is not { } root || _item is not { } item || !GrabPoseHand.TryTrackedHand(root, _side, out var hand))
        {
            Say(GrabPoseLocale.NotTracked);
            return;
        }
        var source = root.GetRegisteredComponent<UserHandPoseInfo>()?.HandPoseSource.Target
            ?? (IHandPoseSource?)root.GetRegisteredComponent<HandPoseStreamManager>();
        var joints = HandPoseHelper.NewRotations();
        bool fingers = source != null && source.IsHandTracked(_side)
            && HandPoseHelper.Read(source, _side, joints, HandPoseHelper.NewPositions(), out _);
        if (fingers)
            HandPoseHelper.ToHierarchy(null, joints);
        Change(GrabPoseLocale.StepCopy, pose =>
        {
            if (pose.PlacesHand.Value)
                Put(pose, item.Slot, in hand, _side);
            if (!fingers)
                return;
            foreach (var type in HandPoseHelper.Fingers)
            {
                var finger = pose.Finger(type);
                if (!finger.Posed.Value)
                    continue;
                GrabPoseMath.Read(type, _side, joints, out var bend, out float spread, out float twist);
                finger.Bend.Value = bend;
                finger.Spread.Value = spread;
                finger.Twist.Value = twist;
            }
        });
        Say(GrabPoseLocale.Copied);
    }

    private GrabPoseMath.Place Starter(Slot slot)
    {
        var up = float3.Up;
        var eye = Me?.HeadSlot is { IsDestroyed: false } head ? head.GlobalPosition : slot.GlobalPosition + float3.Forward;
        if (Me?.Slot is { } body)
            up = body.GlobalRotation * float3.Up;
        var centre = slot.GlobalPosition;
        var half = new float3(0.03f, 0.03f, 0.03f);
        if (SlotBoundsHelper.TryComputeWorldBounds(slot, out var bounds))
        {
            centre = bounds.Center;
            half = bounds.Size * 0.5f;
        }
        var ahead = centre - eye;
        ahead -= up * float3.Dot(ahead, up);
        ahead = ahead.LengthSquared > 1e-6f ? ahead.Normalized : float3.Backward;
        var right = float3.Cross(ahead, up).Normalized;
        // capped, on a wall sized item the hand would start out of reach
        float off = MathF.Min(MathF.Abs(half.x * right.x) + MathF.Abs(half.y * right.y) + MathF.Abs(half.z * right.z), 0.6f * Size);
        return new GrabPoseMath.Place(centre + right * (off + 0.03f * Size), HandPoseHelper.FrameRotation(ahead, right));
    }

    public enum SlideWay
    {
        None,
        Up,
        Side,
        Deep,
    }

    public static SlideWay WayOf(GrabPose pose)
    {
        if (!pose.Slides)
            return SlideWay.None;
        var axis = pose.SlideAxis.Value;
        float x = MathF.Abs(axis.x), y = MathF.Abs(axis.y), z = MathF.Abs(axis.z);
        return y >= x && y >= z ? SlideWay.Up : x >= z ? SlideWay.Side : SlideWay.Deep;
    }

    public void SlideAlong(SlideWay way)
    {
        if (_item is not { } item)
            return;
        Change(GrabPoseLocale.StepChange, pose =>
        {
            if (way == SlideWay.None)
            {
                pose.SlideMin.Value = pose.SlideMax.Value = 0f;
                pose.TurnMin.Value = pose.TurnMax.Value = 0f;
                return;
            }
            var axis = way == SlideWay.Up ? float3.Up : way == SlideWay.Side ? float3.Right : float3.Forward;
            var centre = float3.Zero;
            float reach = 0.1f;
            if (SlotBoundsHelper.TryComputeGeometryBounds(item.Slot, item.Slot, out var bounds) || ColliderBounds(item.Slot, out bounds))
            {
                centre = bounds.Center;
                reach = float3.Dot(bounds.Size * 0.5f, axis);
            }
            float at = float3.Dot(pose.Position.Value - centre, axis);
            pose.SlideAxis.Value = axis;
            pose.SlideCentre.Value = centre;
            pose.SlideMin.Value = MathF.Min(-reach - at, 0f);
            pose.SlideMax.Value = MathF.Max(reach - at, 0f);
        });
    }

    private static bool ColliderBounds(Slot slot, out BoundingBox bounds)
    {
        bounds = BoundingBox.Empty;
        foreach (var collider in OwnParts.Components<Collider>(slot))
        {
            if (collider.IsLocalElement || !collider.Enabled.Value)
                continue;
            var box = collider.GetLocalBounds();
            for (int i = 0; i < 8; i++)
            {
                var corner = new float3((i & 1) == 0 ? box.Min.x : box.Max.x, (i & 2) == 0 ? box.Min.y : box.Max.y, (i & 4) == 0 ? box.Min.z : box.Max.z);
                bounds.Encapsulate(slot.GlobalPointToLocal(collider.Slot.LocalPointToGlobal(corner)));
            }
        }
        return bounds.Min.x <= bounds.Max.x;
    }

    public void TurnRound(float degrees) => Change(GrabPoseLocale.StepChange, pose =>
    {
        pose.TurnMin.Value = -degrees;
        pose.TurnMax.Value = degrees;
    });

    public void SlideIn(GrabPoseSlide when) => Change(GrabPoseLocale.StepChange, pose => pose.SlideWhen.Value = when);

    public void CloseIn(float seconds) => Change(GrabPoseLocale.StepChange, pose => pose.BlendTime.Value = seconds);

    private void Say(LocaleText text)
    {
        _said = text;
        _saidUntil = Now + 6.0;
    }

    private void Hush() => _saidUntil = 0.0;

    public string Words
    {
        get
        {
            if (Copying)
            {
                int left = System.Math.Max((int)System.Math.Ceiling(_copyAt - Now), 1);
                return (_side == Chirality.Left ? GrabPoseLocale.PutLeft(left) : GrabPoseLocale.PutRight(left)).Resolve();
            }
            if (Now < _saidUntil)
                return _said.Resolve();
            if (Group is { } group)
                return (group.Follows.Value switch
                {
                    GrabPoseFollow.Trigger => GrabPoseLocale.HintTrigger,
                    GrabPoseFollow.Grip => GrabPoseLocale.HintGrip,
                    _ => GrabPoseLocale.HintGroup,
                }).Resolve();
            if (Chosen() == null)
                return GrabPoseLocale.HintEmpty.Resolve();
            if (InHeadset)
                return GrabPoseLocale.HintHeadset.Resolve();
            var turn = Engine.Current?.InputInterface?.Actions?.Interaction(Chirality.Right).HoldFreeze;
            return GrabPoseLocale.HintScreen(InputHints.Name(turn)).Resolve();
        }
    }
}
