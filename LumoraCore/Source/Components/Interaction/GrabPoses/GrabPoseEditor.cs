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
    private GrabPoseAxes? _axes;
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
        _axes = new GrabPoseAxes(Slot.AddSlot("Axes"));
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
        _axes?.Destroy();
        _axes = null;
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
        _axes?.Destroy();
        _axes = null;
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
            _axes?.Show(false);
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
        // nothing for the slide or turn is drawn unless the builder ticked it on, the arrows are all of it - xlinka
        ShowAxes(peeks ? null : pose, item.Slot);
    }

    // the slide and turn arrows, only while the builder has them ticked on, round the hand as it is shown - xlinka
    private void ShowAxes(GrabPose? pose, Slot slot)
    {
        if (_axes == null)
            return;
        var rail = pose != null ? new GrabPoseMath.Rail(pose, _side) : default;
        if (!_showAxes || pose == null || Group != null || _playing || !rail.Slides)
        {
            _axes.Show(false);
            return;
        }
        var hand = _shape.Place.Position;
        var at = slot.LocalPointToGlobal(hand);
        // the items space can be scaled, lengths along a line go across with the line
        var line = slot.LocalPointToGlobal(hand + rail.Axis) - at;
        float metre = line.Length;
        bool slides = rail.Max > rail.Min && metre > 1e-6f;
        float wholeMin = 0f, wholeMax = 0f;
        if (slides && Extent(rail.Axis, out var middle, out float reach))
        {
            float there = float3.Dot(middle - hand, rail.Axis);
            wholeMin = there - reach;
            wholeMax = there + reach;
        }
        var centre = slot.LocalPointToGlobal(rail.Centre);
        var turn = slot.LocalPointToGlobal(rail.Centre + rail.TurnAxis) - centre;
        float axisReach = 0.08f;
        if (rail.TurnMax > rail.TurnMin && Extent(rail.TurnAxis, out _, out float turnReach))
            axisReach = turnReach * turn.Length + 0.05f * Size;
        _axes.Show(true);
        _axes.Draw(at, line, slides ? rail.Min * metre : 0f, slides ? rail.Max * metre : 0f, wholeMin * metre, wholeMax * metre,
            turn, centre, rail.TurnMin, rail.TurnMax, axisReach, Size);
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

    // the whole group goes in one step, steps and all - xlinka
    public void DeleteGroup()
    {
        if (_ending || Group is not { } group)
            return;
        BackToHold();
        Try(() => Record(GrabPoseUndo.Removed(this, GrabPoseLocale.StepNoGroup, group)));
    }

    public void DeleteGroup(GrabPoseGroup group)
    {
        if (_ending || group is not { IsDestroyed: false } || !ReferenceEquals(group.Slot, _item?.Slot))
            return;
        Select(group, 0);
        DeleteGroup();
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

    // a preset replaces the fingers posed so far. the first press says so, the second within a few seconds does it, and
    // undo brings them back either way - xlinka
    private string? _asked;
    private double _askedUntil;
    private const double AskSeconds = 4.0;

    private bool Asks(string preset, LocaleText name)
    {
        if (Chosen() is not { } pose || !PosesFingers(pose) || (_asked == preset && Now <= _askedUntil))
        {
            _asked = null;
            return false;
        }
        _asked = preset;
        _askedUntil = Now + AskSeconds;
        Say(GrabPoseLocale.PresetAsk(name));
        return true;
    }

    private static bool PosesFingers(GrabPose pose)
    {
        foreach (var type in HandPoseHelper.Fingers)
        {
            if (pose.Finger(type).Posed.Value)
                return true;
        }
        return false;
    }

    public void OpenHand()
    {
        if (Asks(nameof(OpenHand), GrabPoseLocale.Open))
            return;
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
        Say(GrabPoseLocale.PresetDone);
    }

    public void CloseFingers()
    {
        if (_ending || Chosen() is not { } pose || _item is not { } item || Asks(nameof(CloseFingers), GrabPoseLocale.Close))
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

    // the slide alone, a turn has its own way - xlinka
    public static SlideWay WayOf(GrabPose pose) => pose.SlidesAlong ? WayOf(pose.SlideAxis.Value) : SlideWay.None;

    public static SlideWay TurnWayOf(GrabPose pose)
    {
        if (!pose.TurnsRound)
            return SlideWay.None;
        var axis = pose.TurnAxis.Value;
        return WayOf(axis.LengthSquared > 1e-10f ? axis : pose.SlideAxis.Value);
    }

    private static SlideWay WayOf(float3 axis)
    {
        float x = MathF.Abs(axis.x), y = MathF.Abs(axis.y), z = MathF.Abs(axis.z);
        return y >= x && y >= z ? SlideWay.Up : x >= z ? SlideWay.Side : SlideWay.Deep;
    }

    private static float3 AxisOf(SlideWay way) => way == SlideWay.Up ? float3.Up : way == SlideWay.Side ? float3.Right : float3.Forward;

    // the whole of the item along that way, in its own space
    private bool Extent(float3 axis, out float3 centre, out float reach)
    {
        centre = float3.Zero;
        reach = 0.1f;
        if (_item is not { } item || !(SlotBoundsHelper.TryComputeGeometryBounds(item.Slot, item.Slot, out var bounds) || ColliderBounds(item.Slot, out bounds)))
            return false;
        centre = bounds.Center;
        reach = MathF.Abs(float3.Dot(bounds.Size * 0.5f, new float3(MathF.Abs(axis.x), MathF.Abs(axis.y), MathF.Abs(axis.z))));
        return true;
    }

    public void SlideAlong(SlideWay way)
    {
        if (way == SlideWay.None)
        {
            Change(GrabPoseLocale.StepChange, pose => pose.SlideMin.Value = pose.SlideMax.Value = 0f);
            return;
        }
        var axis = AxisOf(way);
        Extent(axis, out var centre, out float reach);
        Change(GrabPoseLocale.StepChange, pose =>
        {
            float at = float3.Dot(pose.Position.Value - centre, axis);
            Slide(pose, axis, centre, MathF.Min(-reach - at, 0f), MathF.Max(reach - at, 0f));
        });
    }

    // any axis in the items space, and how far either way of where the pose sits, metres. min 0 and max 0 stops it
    public void SetSlide(float3 axis, float min, float max)
    {
        if (!GrabPoseMath.Sane(axis) || axis.LengthSquared < 1e-10f || !float.IsFinite(min) || !float.IsFinite(max))
            return;
        Change(GrabPoseLocale.StepChange, pose => Slide(pose, axis.Normalized, pose.SlideCentre.Value, MathF.Min(min, max), MathF.Max(min, max)));
    }

    // a turn that went round the slide axis keeps going round it when the slide moves to another
    private static void Slide(GrabPose pose, float3 axis, float3 centre, float min, float max)
    {
        if (pose.TurnsRound && pose.TurnAxis.Value.LengthSquared < 1e-10f)
            pose.TurnAxis.Value = pose.SlideAxis.Value;
        if (pose.TurnsRound && pose.SlideCentre.Value != centre)
            centre = pose.SlideCentre.Value;
        pose.SlideAxis.Value = axis;
        pose.SlideCentre.Value = centre;
        pose.SlideMin.Value = min;
        pose.SlideMax.Value = max;
    }

    public void TurnAbout(SlideWay way)
    {
        if (way == SlideWay.None)
        {
            TurnRound(0f);
            return;
        }
        SetTurn(AxisOf(way), Chosen() is { TurnsRound: true } pose ? pose.TurnMin.Value : -90f, Chosen()?.TurnsRound == true ? Chosen()!.TurnMax.Value : 90f);
    }

    // any axis in the items space through the middle of the item, degrees either way. min 0 and max 0 stops it
    public void SetTurn(float3 axis, float min, float max)
    {
        if (!GrabPoseMath.Sane(axis) || axis.LengthSquared < 1e-10f || !float.IsFinite(min) || !float.IsFinite(max))
            return;
        bool known = Extent(axis, out var middle, out _);
        Change(GrabPoseLocale.StepChange, pose =>
        {
            if (known && !pose.SlidesAlong)
                pose.SlideCentre.Value = middle;
            pose.TurnAxis.Value = axis.Normalized;
            pose.TurnMin.Value = MathF.Min(min, max);
            pose.TurnMax.Value = MathF.Max(min, max);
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

    public void TurnRound(float degrees)
    {
        var turn = Chosen() is { } chosen && chosen.TurnAxis.Value.LengthSquared > 1e-10f ? chosen.TurnAxis.Value
            : Chosen()?.SlidesAlong == true ? Chosen()!.SlideAxis.Value : float3.Up;
        bool known = Extent(turn, out var middle, out _);
        Change(GrabPoseLocale.StepChange, pose =>
        {
            // turning alone goes round the middle of the item, not the corner its origin may sit at
            if (degrees > 0f && known && !pose.SlidesAlong && !pose.TurnsRound)
                pose.SlideCentre.Value = middle;
            pose.TurnMin.Value = -degrees;
            pose.TurnMax.Value = degrees;
        });
    }

    public void SlideIn(GrabPoseSlide when) => Change(GrabPoseLocale.StepChange, pose => pose.SlideWhen.Value = when);

    // COPIES
    // the chosen pose copied across any of the items three middle planes at once, every mix of them, so a box can be
    // taken from each of its edges. two planes make a half turn and keep the hand, one or three swap it. a pose for both
    // hands already has its mirror across its own plane, mixes that land where a hand already is are left out - xlinka
    public int CopyMirrored(bool leftRight, bool upDown, bool frontBack)
    {
        if (Chosen() is not { } source)
            return 0;
        var planes = new List<GrabPoseMirror>();
        if (leftRight) planes.Add(GrabPoseMirror.LeftRight);
        if (upDown) planes.Add(GrabPoseMirror.UpDown);
        if (frontBack) planes.Add(GrabPoseMirror.FrontBack);
        var taken = new List<(GrabPoseSide Side, GrabPoseMath.Place Place)> { (source.Hand.Value, GrabPoseMath.PlaceOf(source, source.MadeFor)) };
        var mixes = new List<Mirroring>();
        for (int mask = 1; mask < 1 << planes.Count; mask++)
        {
            var mix = new List<GrabPoseMirror>();
            for (int i = 0; i < planes.Count; i++)
            {
                if ((mask & (1 << i)) != 0)
                    mix.Add(planes[i]);
            }
            var made = Mirror(source, mix);
            if (taken.Exists(t => t.Side == made.Side && GrabPoseMath.Angle(t.Place.Rotation, made.Place.Rotation) < 0.01f
                && float3.DistanceSquared(t.Place.Position, made.Place.Position) < 1e-10f))
                continue;
            taken.Add((made.Side, made.Place));
            mixes.Add(made);
        }
        return MakeCopies(GrabPoseLocale.StepCopies, mixes.Count, (_, copy, n) => mixes[n].Write(copy));
    }

    private readonly struct Mirroring
    {
        public readonly GrabPoseSide Side;
        public readonly GrabPoseMath.Place Place;
        private readonly float3 _axis, _centre, _turnAxis;
        private readonly float _turnMin, _turnMax;

        public Mirroring(GrabPoseSide side, GrabPoseMath.Place place, float3 axis, float3 centre, float3 turnAxis, float turnMin, float turnMax)
        {
            Side = side;
            Place = place;
            _axis = axis;
            _centre = centre;
            _turnAxis = turnAxis;
            _turnMin = turnMin;
            _turnMax = turnMax;
        }

        public void Write(GrabPose copy)
        {
            copy.Hand.Value = Side;
            copy.Position.Value = Place.Position;
            copy.Rotation.Value = Place.Rotation;
            copy.SlideAxis.Value = _axis;
            copy.SlideCentre.Value = _centre;
            copy.TurnAxis.Value = _turnAxis;
            copy.TurnMin.Value = _turnMin;
            copy.TurnMax.Value = _turnMax;
        }
    }

    private static Mirroring Mirror(GrabPose source, List<GrabPoseMirror> planes)
    {
        // a pose for both hands is kept as the right one. an odd count of planes turns a right hand into a left, so that
        // one starts from the left version and comes out right again
        bool swaps = planes.Count % 2 == 1;
        var from = source.Hand.Value == GrabPoseSide.Both && swaps ? Chirality.Left : source.MadeFor;
        var place = GrabPoseMath.PlaceOf(source, from);
        var axis = source.SlideAxis.Value;
        var centre = source.SlideCentre.Value;
        var turnAxis = source.TurnAxis.Value;
        float turnMin = source.TurnMin.Value, turnMax = source.TurnMax.Value;
        if (from != source.MadeFor)
        {
            axis = GrabPoseMath.Mirror(axis, source.MirrorAcross.Value);
            centre = GrabPoseMath.Mirror(centre, source.MirrorAcross.Value);
            turnAxis = GrabPoseMath.Mirror(turnAxis, source.MirrorAcross.Value);
            (turnMin, turnMax) = (-turnMax, -turnMin);
        }
        foreach (var plane in planes)
        {
            place = GrabPoseMath.Flip(in place, plane);
            axis = GrabPoseMath.Mirror(axis, plane);
            centre = GrabPoseMath.Mirror(centre, plane);
            turnAxis = GrabPoseMath.Mirror(turnAxis, plane);
            (turnMin, turnMax) = (-turnMax, -turnMin);
        }
        var side = source.Hand.Value;
        if (side != GrabPoseSide.Both && swaps)
            side = side == GrabPoseSide.Left ? GrabPoseSide.Right : GrabPoseSide.Left;
        return new Mirroring(side, place, axis, centre, turnAxis, turnMin, turnMax);
    }

    // the chosen pose again count times, each one the last turned by turn round the items origin then moved by move,
    // both in the items space. three copies a quarter turn on from each other go round a box with the first - xlinka
    public int CopyOffset(float3 move, floatQ turn, int count)
    {
        if (!GrabPoseMath.Sane(move) || !float.IsFinite(turn.w) || count <= 0)
            return 0;
        turn = GrabPoseMath.Unit(turn);
        return MakeCopies(GrabPoseLocale.StepCopies, System.Math.Min(count, MostCopies), (source, copy, n) =>
        {
            var step = floatQ.Identity;
            var shift = float3.Zero;
            for (int i = 0; i <= n; i++)
            {
                step = (turn * step).Normalized;
                shift = turn * shift + move;
            }
            Moved(source, copy, step, shift);
        });
    }

    private const int MostCopies = 64;

    private int MakeCopies(LocaleText what, int count, Action<GrabPose, GrabPose, int> shape)
    {
        if (_ending || count <= 0 || Listed() is not { } list || Chosen() is not { } source)
            return 0;
        if (_before != null)
            Commit(GrabPoseLocale.StepMove);
        var made = new List<GrabPose>();
        Try(() =>
        {
            for (int n = 0; n < count; n++)
            {
                var copy = list.Add();
                Copy(source, copy);
                shape(source, copy, n);
                made.Add(copy);
            }
        });
        if (made.Count == 0 || _ending)
            return 0;
        Record(GrabPoseUndo.AddedMany(this, what, made));
        Hush();
        return made.Count;
    }

    private static void Moved(GrabPose source, GrabPose copy, floatQ turn, float3 shift)
    {
        copy.Position.Value = turn * source.Position.Value + shift;
        copy.Rotation.Value = (turn * GrabPoseMath.Unit(source.Rotation.Value)).Normalized;
        copy.SlideAxis.Value = turn * source.SlideAxis.Value;
        copy.SlideCentre.Value = turn * source.SlideCentre.Value + shift;
        copy.TurnAxis.Value = turn * source.TurnAxis.Value;
    }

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
