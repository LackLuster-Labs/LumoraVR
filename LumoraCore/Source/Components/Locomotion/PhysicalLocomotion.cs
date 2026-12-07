// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion")]
public class PhysicalLocomotion : SmoothLocomotionBase
{
    protected override string StockName => Fly.Value ? "Fly" : "Walk";

    // installed walk's pace, m/s, 0 keeps the user's own. applied while active, removed when another locomotion takes over
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> Speed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> AirSpeed = new();
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> JumpSpeed = new();
    private (float Speed, float Air, float Jump)? _ownPace;

    // installed walk's gravity, applied and removed the same way
    public readonly Sync<bool> OwnGravity = new();
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float3> Gravity = new(CharacterController.EarthGravity);
    private float3? _ownPull;

    // fly mode = no gravity, stick follows the head, fly axis is straight up/down, walls still stop the body. paced by AirSpeed
    public readonly Sync<bool> Fly = new();

    // GripRadius = metres at user scale
    public readonly Sync<bool> Climb = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> GripRadius = new();
    public readonly Sync<float> FlingScale = new();

    private readonly HandHold _hold = new();
    private readonly HandGrips _grips = new();
    private readonly List<Slot> _touching = new();
    private const double ScaleAfterHold = 2.0;
    private double _heldAt = double.NegativeInfinity;

    // a hand off the wall and back on is still climbing, so both grips stay a climb, not a scale, for a while after -xlinka
    public override bool AllowsSelfScale => !_hold.Holding && (World?.Time.TotalTime ?? 0.0) - _heldAt > ScaleAfterHold;
    private bool _leftWasHeld;
    private bool _rightWasHeld;

    public override LocomotionKind Kind => Fly.Value ? LocomotionKind.Other : LocomotionKind.Walk;

    public override void OnInit()
    {
        base.OnInit();
        Climb.Value = true;
        GripRadius.Value = 0.1f;
        FlingScale.Value = 1f;
    }

    public override bool FallsWithWorld => true;
    public override bool CanActivate() => true;

    private CharacterController _characterController = null!;
    private bool _wasJumpPressed;
    private bool _isCrouching;
    private bool _isSprinting;

    // a quick tap of crouch keeps the body down until the next press, a longer press is only while held -xlinka
    private const double CrouchTapSeconds = 0.2;
    private bool _crouchLocked;
    private bool _crouchWasHeld;
    private double _crouchTapFrom = double.NegativeInfinity;

    protected override void OnActivated()
    {
        base.OnActivated();
        _characterController = Owner?.CharacterController!;
        if (_characterController != null && (Speed.Value > 0f || AirSpeed.Value > 0f || JumpSpeed.Value > 0f))
        {
            _ownPace = (_characterController.Speed, _characterController.AirSpeed, _characterController.JumpSpeed);
            if (Speed.Value > 0f)
                _characterController.Speed = Speed.Value;
            if (AirSpeed.Value > 0f)
                _characterController.AirSpeed = AirSpeed.Value;
            if (JumpSpeed.Value > 0f)
                _characterController.JumpSpeed = JumpSpeed.Value;
        }
        if (_characterController != null && OwnGravity.Value)
        {
            _ownPull = _characterController.Gravity.Value;
            using (World?.DataModelPermissions?.EnterSystemBypass())
                _characterController.Gravity.Value = Gravity.Value;
        }
        _wasJumpPressed = false;
        _isCrouching = false;
        _isSprinting = false;
        _crouchLocked = false;
        _crouchWasHeld = true;
        _crouchTapFrom = double.NegativeInfinity;
        _leftWasHeld = true;
        _rightWasHeld = true;
        if (_characterController != null)
            _characterController.Flying = Fly.Value;

        // resume gravity/collision in case noclip left it suspended, except while seated, the seat parked it
        Owner?.ResumeCharacter();

        // desktop look needs mouse capture, VR uses the headset
        if (!IsVRActive())
            Owner?.InputState?.SetMouseCaptureRequested(true);
    }

    protected override void OnDeactivated()
    {
        LetGo(fling: false);
        if (_characterController != null)
            _characterController.Flying = false;
        if (_ownPace is { } own && _characterController != null)
            (_characterController.Speed, _characterController.AirSpeed, _characterController.JumpSpeed) = own;
        _ownPace = null;
        if (_ownPull is { } pull && _characterController != null)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                _characterController.Gravity.Value = pull;
        }
        _ownPull = null;
        _characterController = null!;
        base.OnDeactivated();
    }

    public override void OnModuleUpdate(float delta)
    {
        if (Owner == null || _characterController == null || !_characterController.IsReady)
            return;

        UpdateCrouchLock(!MovementBlocked && !Fly.Value);

        if (InputBlocked)
        {
            LetGo(fling: false);
            _characterController.SetMovementDirection(float3.Zero);
            return;
        }

        // seated, keep servicing the turn axis and leave jump alone, jump is how the seat lets go
        if (MovementBlocked)
        {
            LetGo(fling: false);
            _characterController.SetMovementDirection(float3.Zero);
            ApplyTurn(delta);
            return;
        }

        if (InputInterface == null && Engine.Current?.InputInterface != null)
        {
            return;
        }

        if (Climb.Value && UpdateClimb(delta))
        {
            ApplyTurn(delta);
            return;
        }

        ApplyMovement();
        ApplyTurn(delta);
        ApplyActions();
    }

    // true while a hand holds on, letting go or the other hand grabbing ends it - xlinka
    private bool UpdateClimb(float delta)
    {
        var root = Owner.UserRoot;
        if (root == null || root.IsDestroyed)
            return false;
        var input = InputInterface;
        bool left = _grips.Held(root, input, Chirality.Left);
        bool right = _grips.Held(root, input, Chirality.Right);
        bool leftClosed = left && !_leftWasHeld;
        bool rightClosed = right && !_rightWasHeld;
        _leftWasHeld = left;
        _rightWasHeld = right;

        if (_hold.Holding && !(_hold.Side == Chirality.Left ? left : right))
            LetGo(fling: true);
        if (rightClosed)
            TryTakeHold(root, Chirality.Right);
        if (leftClosed)
            TryTakeHold(root, Chirality.Left);
        if (!_hold.Holding)
            return false;

        _heldAt = World?.Time.TotalTime ?? 0.0;
        _characterController.SetMovementDirection(float3.Zero);
        _hold.Pull(root, delta);
        return true;
    }

    private void TryTakeHold(UserRoot root, Chirality side)
    {
        if (HandHold.HandSlot(root, side) is not { } hand)
            return;
        float scale = root.GlobalScale > 0f ? root.GlobalScale : 1f;
        float reach = (GripRadius.Value > 0f ? GripRadius.Value : 0.1f) * scale;
        var point = hand.GlobalPosition;
        if (!HandHold.ClimbableWithin(root, point, reach, _touching))
            return;
        _hold.Begin(side, point);
        _characterController.SetSimulationEnabled(false);
    }

    private void LetGo(bool fling)
    {
        if (!_hold.Holding)
            return;
        var velocity = _hold.Velocity * (FlingScale.Value > 0f ? FlingScale.Value : 1f);
        _hold.End();
        if (_characterController == null)
            return;
        Owner?.ResumeCharacter();
        if (fling)
            _characterController.SetBodyVelocity(velocity);
    }

    private void ApplyMovement()
    {
        var rawAxis = MovementInputs.ReadMovementAxis(InputInterface);
        if (ExclusiveAxisMode)
            rawAxis = MovementInputs.SnapToDominantAxis(rawAxis);
        var axis = MovementInputs.ShapeMovement(rawAxis, MovementDeadzone, MovementExponent);

        bool grounded = _characterController.IsGrounded();
        // weightless and off the ground, no floor to walk on so the stick is the only way back
        if (Fly.Value || (_characterController.Weightless && !grounded))
        {
            var fly = FlyDirection(axis);
            _characterController.SetMovementDirection(Fly.Value ? fly : fly * AirSteering());
            return;
        }

        float3 moveDir = float3.Zero;
        if (axis.LengthSquared > 1e-6f)
        {
            // kept at its length, the controller walks that fraction of its pace so the stick sets the speed
            Owner.GetMovementBasis(out var forward, out var right);
            moveDir = forward * axis.y + right * axis.x;
            if (moveDir.LengthSquared > 1f)
                moveDir = moveDir.Normalized;
            if (Owner.SlowWalk)
                moveDir *= LocomotionController.SlowWalkPace;
        }
        _characterController.SetMovementDirection(grounded ? moveDir : moveDir * AirSteering());
    }

    // airborne the stick steers no faster than walk pace so a swim script stilling the walk stills the steering too
    // under HeldPace the stick lets go, a pace that small would only brake the drift the world set going - xlinka
    private const float HeldPace = 0.01f;

    private float AirSteering()
    {
        float walk = _characterController.Speed;
        float air = _characterController.AirSpeed;
        if (!(walk >= HeldPace))
            return 0f;
        return air > walk ? walk / air : 1f;
    }

    // the view with pitch, or the hand with hand-follow on. the fly axis adds straight up/down
    private float3 FlyDirection(float2 axis)
    {
        float vertical = MovementInputs.ReadVerticalAxis(InputInterface);
        float3 look = Owner.GetFlyLook();
        float3 forward = Owner.TryGetHandMoveDirection(out var hand) ? hand : look;
        float3 up = _characterController.Up;
        float3 right = float3.Cross(look, up);
        right = right.LengthSquared < 1e-4f ? float3.Right : right.Normalized;
        float3 move = forward * axis.y + right * axis.x + up * vertical;
        if (move.LengthSquared > 1f)
            move = move.Normalized;
        if (Owner.SlowWalk)
            move *= LocomotionController.SlowWalkPace;
        return move;
    }

    private void ApplyTurn(float delta)
    {
        // desktop ReadTurnAxis is 0 and TurnStep no-ops. VR feeds right stick X
        float axis = MovementInputs.ReadTurnAxis(InputInterface);
        Turn.Update(axis, delta);
    }

    // edges get watched everywhere so a key held through a seat or a text field isnt a fresh press after. only a
    // walking press locks or lets go, the seat owns crouch while seated and flying drops the lock - xlinka
    private void UpdateCrouchLock(bool walking)
    {
        bool held = MovementInputs.ReadCrouch(InputInterface);
        double now = World?.Time.TotalTime ?? 0.0;
        if (Fly.Value)
            _crouchLocked = false;
        if (held && !_crouchWasHeld)
        {
            // the press that lets a lock go never sets it again on the way up
            _crouchTapFrom = walking && !_crouchLocked ? now : double.NegativeInfinity;
            if (walking)
                _crouchLocked = false;
        }
        else if (!held && _crouchWasHeld && walking && now - _crouchTapFrom <= CrouchTapSeconds)
            _crouchLocked = true;
        _crouchWasHeld = held;
    }

    private void ApplyActions()
    {
        if (Fly.Value)
        {
            if (_isCrouching)
            {
                _isCrouching = false;
                _characterController.SetCrouching(false);
            }
            bool sprint = MovementInputs.ReadSprint(InputInterface);
            if (sprint != _isSprinting)
            {
                _isSprinting = sprint;
                _characterController.SetSprinting(sprint);
            }
            return;
        }

        bool jumpPressed = MovementInputs.ReadJump(InputInterface);
        if (jumpPressed && !_wasJumpPressed)
            _characterController.RequestJump();
        _wasJumpPressed = jumpPressed;

        bool crouch = _crouchLocked || MovementInputs.ReadCrouch(InputInterface);
        if (crouch != _isCrouching)
        {
            _isCrouching = crouch;
            _characterController.SetCrouching(_isCrouching);
        }

        bool sprintPressed = MovementInputs.ReadSprint(InputInterface);
        bool wantsSprint = sprintPressed && !_isCrouching;
        if (wantsSprint != _isSprinting)
        {
            _isSprinting = wantsSprint;
            _characterController.SetSprinting(_isSprinting);
        }
    }

    private bool IsVRActive()
    {
        var input = InputInterface ?? Engine.Current?.InputInterface;
        if (input == null) return false;
        bool controllersTracked = input.LeftController?.IsTracked == true || input.RightController?.IsTracked == true;
        bool headTracked = input.HeadDevice?.IsTracked == true;
        return input.VR_Active && (controllersTracked || headTracked);
    }
}
