// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// early order so it steps before the component pass and world-space bakes like laser, IK and nameplates get the moved
// root
// order 0 input lands next frame. stay after TrackedDeviceDriver (-1000000) so rebase reads a fresh head pose,
// ordering here is a right mess -xlinka
[ComponentCategory("Physics")]
[DefaultUpdateOrder(-500000)]
public class CharacterController : ImplementableComponent, IColliderOwner
{
    [OldName("HeadReference")]
    public readonly SyncRef<Slot> HeadSlot = new();

    // gravity on this user, m/s^2 at scale 1, read by every machine so the body solves the same everywhere
    // in the space of the roots parent slot, the world for most, so it tips with a ridden platform. Pull is it in
    // world space
    // up is opposite it, zero floats them with their last up
    public static readonly float3 EarthGravity = new(0f, -9.81f, 0f);
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float3> Gravity = new(EarthGravity);

    // GROUND
    // metres and degrees at a size of one, against their own up. old saves have none of these and load on the defaults -xlinka

    // a ledge walked into is walked onto when the body lifted this far could go StepReach further on -xlinka
    [Quantity(typeof(DistanceKind))]
    [OldName("StepUpHeight")]
    public readonly Sync<float> StepHeight = new(0.5f);
    [Quantity(typeof(DistanceKind))]
    [OldName("StepUpCheckDistance")]
    public readonly Sync<float> StepReach = new(0.25f);
    // what the step-up lift was doing when it ends goes on into the walk instead of being dropped -xlinka
    [OldName("KillVerticalVelocityAfterStepUp")]
    public readonly Sync<bool> StopRiseAfterStep = new();
    // walking off ground's tilt with nothing this far under the feet lets go instead of holding on round the edge -xlinka
    [Quantity(typeof(DistanceKind))]
    [OldName("EdgeDetectionDepth")]
    public readonly Sync<float> LedgeDepth = new(0.25f);
    // holds the body to what it walks on, over bumps and downhill, zero lets every drop lift it off -xlinka
    [OldName("MaximumGlueForce")]
    public readonly Sync<float> GroundHoldForce = new(5000f);
    // walked on up to traction, stood against and slid down up to support, a wall past it -xlinka
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("MaximumTractionSlope")]
    public readonly Sync<float> WalkableSlope = new(45f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("MaximumSupportSlope")]
    public readonly Sync<float> StandableSlope = new(75f);
    // pace and jump on ground too steep to walk and not too steep to stand against -xlinka
    [Quantity(typeof(SpeedKind))]
    [OldName("SlidingSpeed")]
    public readonly Sync<float> SlideSpeed = new(3f);
    [Quantity(typeof(SpeedKind))]
    [OldName("SlidingJumpSpeed")]
    public readonly Sync<float> SlideJumpSpeed = new(3f);

    // MOVEMENT PARAMETERS

    public float Speed { get; set; } = 5.0f;
    public float AirSpeed { get; set; } = 1.0f;
    public float JumpSpeed { get; set; } = 6.0f;
    public float CrouchSpeed { get; set; } = 2.5f;
    public float SprintMultiplier { get; set; } = 1.7f;
    public float StandingHeight { get; set; } = 1.8f;
    public float CrouchHeight { get; set; } = 1.4f;
    public float CrouchTransitionSpeed { get; set; } = 8.0f;

    // no gravity no ground, move direction followed on all three axes at AirSpeed and walls still stop the body
    // set by a flying locomotion while its active
    public bool Flying { get; set; }

    // STATE

    private readonly List<Collider> _colliders = new List<Collider>();
    private bool _isReady = false;
    private bool _isCrouching = false;
    private bool _isSprinting = false;
    private float3 _velocity = float3.Zero;

    private UserRoot _userRoot = null!;

    public enum MovementState { Grounded, InAir }
    private MovementState _currentState = MovementState.InAir;

    private ICharacterControllerHook CharacterHook => (Hook as ICharacterControllerHook) ?? null!;

    // IColliderOwner IMPLEMENTATION

    public bool Kinematic => false;

    public void OnColliderAdded(Collider collider)
    {
        if (!_colliders.Contains(collider))
        {
            _colliders.Add(collider);
            // shapes are built at setup, a collider added later needs its own
            if (_isReady)
                CharacterHook?.AddColliderShape(collider);
            LumoraLogger.Debug($"CharacterController: Added collider {collider.GetType().Name}");
        }
    }

    public void OnColliderRemoved(Collider collider)
    {
        if (_colliders.Remove(collider))
        {
            CharacterHook?.RemoveColliderShape(collider);
            LumoraLogger.Debug($"CharacterController: Removed collider {collider.GetType().Name}");
        }
    }

    // avatar fit or inspector edit of the capsule. the hook refits on the step after its ApplyChanges so the pushed
    // body matches the collider
    public void OnColliderShapeChanged(Collider collider)
    {
        if (_colliders.Contains(collider))
            RunApplyChanges();
    }

    public void PostprocessBoundsOffset(ref float3 offset) { }

    // INITIALIZATION

    public override void OnAwake()
    {
        base.OnAwake();
        _userRoot = Slot.GetComponent<UserRoot>();
        if (_userRoot == null)
            LumoraLogger.Warn("CharacterController: No UserRoot found!");
    }

    public override void OnStart()
    {
        base.OnStart();
        TryInitializeLocalUser();
    }

    private void DiscoverColliders()
    {
        _colliders.Clear();
        foreach (var component in Slot.Components)
        {
            if (component is Collider collider &&
                collider.Enabled &&
                collider.Type.Value == ColliderType.CharacterOnly)
            {
                _colliders.Add(collider);
                LumoraLogger.Debug($"CharacterController: Found {collider.GetType().Name} with Type=CharacterController");
            }
        }

        if (_colliders.Count > 1)
            LumoraLogger.Warn($"CharacterController: Found {_colliders.Count} colliders, using first one");

        LumoraLogger.Debug($"CharacterController: Discovered {_colliders.Count} colliders in same slot");
    }

    public IReadOnlyList<Collider> GetColliders() => _colliders;

    // GRAVITY

    // anything past this is a typo not a world, 1000 m/s^2 crosses a room in a tenth of a second
    public const float MaxGravity = 1000f;

    private const float WeightlessBelow = 1e-3f;

    private float3 _gravitySeen = EarthGravity;
    private floatQ _spaceSeen = floatQ.Identity;
    private float3 _pull = EarthGravity;
    private float3 _up = float3.Up;
    private floatQ _upFrame = floatQ.Identity;
    private Slot? _spaceSlot;
    private bool _spaceIsSeat;

    // rotation of the space Gravity is in, the root's parent. a seat keeps its own, the world is identity
    public floatQ GravitySpace
    {
        get
        {
            var parent = Slot?.Parent;
            if (parent == null || parent.IsDestroyed || parent.IsRootSlot)
                return floatQ.Identity;
            if (!ReferenceEquals(parent, _spaceSlot))
            {
                _spaceSlot = parent;
                _spaceIsSeat = parent.GetComponent<Avatar.Seat>() != null;
            }
            return _spaceIsSeat ? floatQ.Identity : parent.GlobalRotation;
        }
    }

    // takes world-space gravity and stores it in GravitySpace
    public void SetPullThroughWorld(float3 gravity)
    {
        var space = GravitySpace;
        Gravity.Value = space == floatQ.Identity ? gravity : space.Inverse * gravity;
    }

    private void ReadGravity()
    {
        float3 held = Gravity.Value;
        var space = GravitySpace;
        if (held == _gravitySeen && space == _spaceSeen)
            return;
        _gravitySeen = held;
        _spaceSeen = space;
        float3 gravity = space == floatQ.Identity ? held : space * held;
        double squared = (double)gravity.x * gravity.x + (double)gravity.y * gravity.y + (double)gravity.z * gravity.z;
        if (double.IsNaN(squared) || double.IsInfinity(squared))
        {
            _pull = float3.Zero;
            return;
        }
        double length = System.Math.Sqrt(squared);
        _pull = length > MaxGravity ? gravity * (float)(MaxGravity / length) : gravity;
        if (length < WeightlessBelow)
            return;
        float3 up = -gravity * (float)(1.0 / length);
        _up = up;
        _upFrame = up == float3.Up ? floatQ.Identity : CharacterMotion.Swing(float3.Up, up, float3.Forward);
    }

    // world gravity at scale 1, finite and clamped whatever was written
    public float3 Pull
    {
        get
        {
            ReadGravity();
            return _pull;
        }
    }

    public bool Weightless => Pull.LengthSquared < WeightlessBelow * WeightlessBelow;

    // opposite the pull, keeps the last up while weightless
    public float3 Up
    {
        get
        {
            ReadGravity();
            return _up;
        }
    }

    // rotates world up onto Up, for motion in the user's own frame
    public floatQ UpFrame
    {
        get
        {
            ReadGravity();
            return _upFrame;
        }
    }

    // body rotation away from world up, follows Up over time with the root turning along
    // local user's machine only, where the root is written
    private floatQ _stand = floatQ.Identity;

    public floatQ Stand => _stand;

    public float3 StandUp => _stand * float3.Up;

    // true when both Up and the stand are world up, code reading world up is right for this user
    public bool OnWorldUp => float3.Dot(Up, float3.Up) > 0.9999f && float3.Dot(StandUp, float3.Up) > 0.9999f;

    // reorienting reads as a fall, quick but capped and eased so a headset doesnt snap, and it always finishes
    private const float StandTurnRate = 3f;
    private const float StandTurnMostSpeed = 3.5f;
    private const float StandTurnLeastSpeed = 0.35f;
    private const float StandDoneCos = 0.9999999f;

    // the stand is the roots rotation. a turn of the root from anything else, a graph aiming it along a floor normal
    // or a tilt, is taken as is
    // not reapplied, not snapped upright by desktop look, eased back to Up from where it really is. weightless, Up
    // stays wherever that leaves them -xlinka
    internal void FollowRoot()
    {
        if (Slot == null)
            return;
        float3 rootUp = Slot.GlobalRotation * float3.Up;
        float3 now = StandUp;
        if (float3.Dot(rootUp, now) >= StandDoneCos)
            return;
        if (Slot.GetComponent<LocomotionController>()?.SeatHoldsCharacter == true)
            return;
        floatQ swing = CharacterMotion.Swing(now, rootUp, _userRoot?.HeadFacingDirection ?? float3.Backward);
        _stand = (swing * _stand).Normalized;
        if (Weightless)
        {
            _up = rootUp;
            _upFrame = float3.Dot(rootUp, float3.Up) >= StandDoneCos ? floatQ.Identity : CharacterMotion.Swing(float3.Up, rootUp, float3.Forward);
        }
    }

    private void TurnToStand(float delta)
    {
        FollowRoot();
        float3 target = Up;
        float3 now = StandUp;
        float cos = System.Math.Clamp(float3.Dot(now, target), -1f, 1f);
        if (cos >= StandDoneCos && (_stand == floatQ.Identity || float3.Dot(target, float3.Up) < StandDoneCos))
            return;
        // seated, the seat holds the rig and the turn resumes when it lets go
        if (Slot.GetComponent<LocomotionController>()?.SeatHoldsCharacter == true)
            return;

        float angle = MathF.Acos(cos);
        float eased = MathF.Min(angle * (1f - MathF.Exp(-StandTurnRate * delta)), StandTurnMostSpeed * delta);
        float step = MathF.Min(angle, MathF.Max(eased, StandTurnLeastSpeed * delta));
        bool arrives = step >= angle || cos >= StandDoneCos;
        floatQ swing = CharacterMotion.Swing(now, target, _userRoot?.HeadFacingDirection ?? float3.Backward);
        if (!arrives)
            swing = floatQ.Slerp(floatQ.Identity, swing, step / MathF.Max(angle, 1e-6f));
        _stand = (swing * _stand).Normalized;

        if (_userRoot != null && swing != floatQ.Identity)
        {
            // pivot at mid body so feet and head both stay in a room the turned body still fits in
            using (World?.DataModelPermissions?.EnterSystemBypass())
                _userRoot.TurnAbout(swing, (_userRoot.HeadPosition + _userRoot.GroundProjectedHeadPosition) * 0.5f);
        }

        // back on world up, no leftover yaw to carry and desktop heading reads the worlds again
        if (arrives && float3.Dot(target, float3.Up) >= StandDoneCos)
        {
            _stand = floatQ.Identity;
            Slot.GetComponent<LocomotionController>()?.SyncYawFromRoot();
        }
    }

    // arriving is already a jump so finish the turn first or the capsule lands across the surface and fucks off out
    // the wrong side
    private void FinishTurn()
    {
        FollowRoot();
        float3 now = StandUp;
        if (_userRoot == null || float3.Dot(now, Up) >= StandDoneCos || Slot.GetComponent<LocomotionController>()?.SeatHoldsCharacter == true)
            return;
        floatQ swing = CharacterMotion.Swing(now, Up, _userRoot.HeadFacingDirection);
        _stand = (swing * _stand).Normalized;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            _userRoot.TurnBy(swing);
    }


    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        // unfocused world, dont let the cached walk velocity and gravity move a parked avatar
        if (World?.IsFocused != true)
            return;

        if (!_isReady)
            TryInitializeLocalUser();

        if (!(_userRoot?.IsLocalUserRoot ?? false))
            return;

        TurnToStand(delta);

        // per render frame not a fixed tick, a 60Hz root on a 90-144Hz headset stutters like shit
        // camera output runs after the engine update in the same frame so the result shows immediately
        if (_isReady && CharacterHook != null)
            CharacterHook.Simulate(delta);
    }

    private void TryInitializeLocalUser()
    {
        if (_isReady)
            return;

        if (_userRoot == null)
        {
            _userRoot = Slot.GetComponent<UserRoot>();
            if (_userRoot == null)
                return;
        }

        if (!_userRoot.IsLocalUserRoot)
            return;

        DiscoverColliders();

        if (CharacterHook != null)
        {
            foreach (var collider in _colliders)
                CharacterHook.AddColliderShape(collider);

            RunApplyChanges();
            LumoraLogger.Debug("CharacterController: Physics enabled!");
        }
        else
        {
            LumoraLogger.Warn("CharacterController: CharacterHook is null!");
        }

        _isReady = true;
        LumoraLogger.Debug($"CharacterController: Initialized for local user '{_userRoot.ActiveUser.UserName.Value}' with {_colliders.Count} colliders");
    }

    // PUBLIC API (Called by LocomotionController)

    public bool IsReady => _isReady;

    public void SetMovementDirection(float3 direction)
    {
        // an avatar's own animation reads this as the walk. world x and z are the floor only on world up -xlinka
        if (OnWorldUp)
        {
            _velocity = new float3(direction.x, _velocity.y, direction.z);
        }
        else
        {
            float3 up = Up;
            _velocity = direction - up * float3.Dot(direction, up);
        }
        CharacterHook?.SetMovementDirection(direction);
    }

    // pauses gravity and collision stepping so noclip and the like can move the rig without the controller fighting it
    public void SetSimulationEnabled(bool enabled)
    {
        CharacterHook?.SetSimulationEnabled(enabled);
    }

    public void RequestJump()
    {
        CharacterHook?.RequestJump();
    }

    public void SetCrouching(bool crouching)
    {
        _isCrouching = crouching;
        if (crouching)
            _isSprinting = false;
        CharacterHook?.SetCrouching(crouching);
    }

    public void SetSprinting(bool sprinting)
    {
        if (_isCrouching)
        {
            _isSprinting = false;
            return;
        }
        _isSprinting = sprinting;
    }

    public bool IsCrouching => _isCrouching;
    public bool IsSprinting => _isSprinting;

    public float GetCurrentSpeed()
    {
        if (_isCrouching) return CrouchSpeed;
        if (_currentState == MovementState.InAir) return AirSpeed;
        return _isSprinting ? Speed * SprintMultiplier : Speed;
    }

    public void Teleport(float3 position)
    {
        FinishTurn();
        if (CharacterHook != null)
            CharacterHook.Teleport(position);
        else
            Slot.GlobalPosition = position;
    }

    public bool IsGrounded()
    {
        if (CharacterHook != null)
            return CharacterHook.IsOnFloor();
        return _currentState == MovementState.Grounded;
    }

    public float3 GetVelocity() => _velocity;

    // body velocity from the physics step, m/s world space. setting it is a push the step continues from
    // only the local user's character steps
    public float3 BodyVelocity => CharacterHook?.Velocity ?? float3.Zero;

    public void SetBodyVelocity(float3 velocity) => CharacterHook?.SetVelocity(velocity);

    // CLEANUP

    public override void OnDestroy()
    {
        _colliders.Clear();
        base.OnDestroy();
        LumoraLogger.Debug("CharacterController: Destroyed");
    }
}
