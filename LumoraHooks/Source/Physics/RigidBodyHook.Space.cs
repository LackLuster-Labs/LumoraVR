// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Math;
using LumoraRigidBody = Lumora.Core.Components.RigidBody;

namespace Lumora.Godot.Hooks;

// WITH EXTRAS. a body that was ever held by its physics or given a simulation space. hardly any are, so all the others
// only pay for one flag check
// IN A SIMULATION SPACE. the engine only knows the world, so whatever the space moved since last time gets added to the
// engine body and to every pose kept here. the node is placed in the world so its parent node cant move it - xlinka
public partial class RigidBodyHook
{
    // where the space was when the engine body and the poses kept here were last moved along with it
    private LumoraRigidBody.SpaceMark _bodyMark;
    private LumoraRigidBody.SpaceMark _poseMark;
    private bool _inSpaceDrawn;

    private bool _extras;

    // true with extras or on the gpu, so PumpAwake only checks one flag
    private bool _aside;

    public void ExtrasCame()
    {
        _extras = _aside = true;
        QueueApply();
    }

    private void SettleWithExtras()
    {
        Owner.SettleSpace();
        GoWithSpace();
        FollowSpace();
        bool woken = CarryStanding() || _gripping || Owner.Gripped != null;
        var size = _shapeScale;
        Settle(woken);
        // the node is placed in the world so no parent resizes it, it has to be redrawn here
        if (_inSpaceDrawn && (size != _shapeScale || (_remote && !float.IsFinite(_drawnPos.x))))
            Redraw(_remote ? _shownPos : _driving ? _currPos : Owner.Slot.GlobalPosition, _remote ? _shownRot : _driving ? _currRot : Owner.Slot.GlobalRotation);
        Grip(AwakeIndex >= 0 && !_frozen && !_remote && !_gpuActive);
    }

    // one awake body before its frame, gives how many steps its pose may wait to be written. whats in a hand doesnt wait
    private int PumpExtras(int ticks, int stride)
    {
        if (!_body.IsValid || Owner is not { IsDestroyed: false } owner)
            return stride;
        // the parent can be a body that already had its turn in this pass. that only gets announced at the end of the update, so
        // without this it looks like something dragged this body off - xlinka
        owner.SettleSpace();
        if (owner.InSpace)
        {
            GoWithSpace();
            if (ticks > 0 && State != null)
            {
                if (_readFrame != _pump!.Frame)
                    ReadStep(ticks, _pump.Frame);
                if (_readFrame == _pump.Frame)
                    CarryBody(ref _readPos, ref _readRot);
            }
        }
        return _gripping ? 1 : stride;
    }

    private void MarkHere()
    {
        if (_extras && Owner.InSpace)
            _bodyMark = _poseMark = Owner.MarkSpace();
    }

    // catches up with a space that moved while the body slept or wasnt stepped
    private bool CarryStanding()
    {
        if (!Owner.InSpace)
            return false;
        // not simulated here, the body already gets put where the slot is on every move
        if (_remote || !Owner.IsSimulationOwner)
        {
            _bodyMark = Owner.MarkSpace();
            return false;
        }
        if (State is not { } standing)
            return false;
        var at = standing.Transform;
        var q = at.Basis.GetRotationQuaternion();
        var position = ToCore(at.Origin);
        var rotation = new floatQ(q.X, q.Y, q.Z, q.W);
        return CarryBody(ref position, ref rotation);
    }

    public void SlotMovedWithSpace()
    {
        if (!_body.IsValid || Owner == null || Owner.IsDestroyed)
            return;
        GoWithSpace();
        if (_remote && Owner.InSpace && !Owner.IsSimulationOwner)
        {
            var slot = Owner.Slot;
            var position = slot.GlobalPosition;
            var rotation = slot.GlobalRotation;
            FollowPose(position, rotation);
            if (slot.GlobalScale != _shapeScale)
                QueueApply();
            // only the parent or the space moved, so keep going toward the last pose that came in
            if (!MovedFromOutside(position, rotation))
                return;
        }
        SlotMoved();
    }

    private void DrawInSpace(SlotHook node, in float3 position, in floatQ rotation, bool still)
    {
        if (_pump is { FewMoving: false } && DrawDirect(node, position, rotation, still))
            return;
        if (still && !_directDrawn)
            return;
        EndDirect();
        _drawnPos = position;
        _drawnRot = rotation;
        node.PlaceInWorld(position, rotation, Owner.Slot.GlobalScale, _pump?.RootTransform ?? Transform3D.Identity);
        if (_pump is { FewMoving: true })
            MovingShadowCasters.NoteMoved(node);
    }

    // shifts every pose kept here by what the space moved since the last time
    private void GoWithSpace()
    {
        if (Owner is not { InSpace: true } owner)
            return;
        var now = owner.MarkSpace();
        var was = _poseMark;
        _poseMark = now;
        if (!was.Moved(now))
            return;
        was.Carry(now, ref _prevPos, ref _prevRot);
        was.Carry(now, ref _currPos, ref _currRot);
        was.Carry(now, ref _writtenPos, ref _writtenRot);
        was.Carry(now, ref _fromPos, ref _fromRot);
        was.Carry(now, ref _targetPos, ref _targetRot);
        was.Carry(now, ref _shownPos, ref _shownRot);
        if (float.IsFinite(_drawnPos.x))
            was.Carry(now, ref _drawnPos, ref _drawnRot);
    }

    // same for the engine body, its velocity turns along too. true when it moved
    private bool CarryBody(ref float3 position, ref floatQ rotation)
    {
        if (Owner is not { InSpace: true } owner)
            return false;
        var now = owner.MarkSpace();
        var was = _bodyMark;
        _bodyMark = now;
        if (!was.Moved(now))
            return false;
        was.Carry(now, ref position, ref rotation);
        PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.Transform,
            new Transform3D(new Basis(new Quaternion(rotation.x, rotation.y, rotation.z, rotation.w)), new Vector3(position.x, position.y, position.z)));
        if (State is { } state)
        {
            var linear = was.Turned(now, ToCore(state.LinearVelocity));
            var angular = was.Turned(now, ToCore(state.AngularVelocity));
            PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.LinearVelocity, new Vector3(linear.x, linear.y, linear.z));
            PhysicsServer3D.BodySetState(_body, PhysicsServer3D.BodyState.AngularVelocity, new Vector3(angular.x, angular.y, angular.z));
        }
        return true;
    }

    private void FollowSpace()
    {
        bool now = Owner is { IsDestroyed: false, InSpace: true };
        if (now == _inSpaceDrawn)
            return;
        _inSpaceDrawn = now;
        _slotHook = null;
        var slot = Owner!.Slot;
        _bodyMark = _poseMark = Owner.MarkSpace();
        if (now)
        {
            slot.NodePoseDriven = true;
            float3 at = _driving && float.IsFinite(_drawnPos.x) ? _drawnPos : slot.GlobalPosition;
            var turn = _driving && float.IsFinite(_drawnPos.x) ? _drawnRot : slot.GlobalRotation;
            Redraw(at, turn);
            return;
        }
        slot.NodePoseDriven = _driving;
        (slot.Hook as SlotHook)?.LeaveWorld();
        if (!_driving)
            (slot.Hook as SlotHook)?.EndDrive();
        _drawnPos = new float3(float.NaN, float.NaN, float.NaN);
    }

    private void Redraw(in float3 position, in floatQ rotation)
    {
        _drawnPos = new float3(float.NaN, float.NaN, float.NaN);
        DrawAt(position, rotation);
    }

    // runs when the space moves after the body was drawn, or while the body is asleep
    public void SpaceMoved()
    {
        if (!_body.IsValid || Owner is not { IsDestroyed: false, InSpace: true })
            return;
        bool drawn = float.IsFinite(_drawnPos.x);
        GoWithSpace();
        if (_inSpaceDrawn)
            Redraw(drawn && _driving ? _drawnPos : Owner.Slot.GlobalPosition, drawn && _driving ? _drawnRot : Owner.Slot.GlobalRotation);
        // a sleeping body has to be moved along here, an awake one does it on its next step
        if (AwakeIndex < 0 && !_remote && _bodyMark.Moved(Owner.MarkSpace()))
            QueueApply();
    }
}
