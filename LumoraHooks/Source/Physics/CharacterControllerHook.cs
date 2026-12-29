// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using System.Collections.Generic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// every step RE-BASE from the engine root, simulate, write back only the delta
// root edits like turns, teleport, walking join on the next re-base. velocity never zeroed
// stepped once per render frame on main, MoveAndSlide is a kinematic test-move so its safe outside the physics tick -xlinka
[ImplementableHook(typeof(CharacterController))]
public partial class CharacterControllerHook : ComponentHook<CharacterController>, ICharacterControllerHook
{
    // how fast airborne input builds velocity toward AirSpeed, m/s^2. air control only ADDS toward the move direction
    // capped per frame by this so it steers without braking existing momentum -xlinka
    private const float AirControlAcceleration = 12f;

    // seconds before touching down that a press still counts, a press mid-fall must not jump again on landing -xlinka
    private const float JumpBufferSeconds = 0.12f;

    private CharacterBody3D _characterBody = null!;
    private Dictionary<Collider, CollisionShape3D> _collisionShapes = new Dictionary<Collider, CollisionShape3D>();
    private Vector3 _velocity;
    private Vector3 _moveDirection;
    private bool _jumpRequested;
    private float _jumpRequestAge;
    private bool _simulationEnabled = true;
    private bool _isCrouching;
    private float _currentHeight;
    private float _targetHeight;
    private bool _shapesDirty = true;
    private float _shapeScale = float.NaN;
    private float _steppedHorizontalSpeed;
    private StreamedTransform _rootStreamDriver = null!;

    // LEAN
    // no stick, feet down, sideways push-out goes into a root-local offset up to LeanAllowance and past that the root
    // a head inside something drops the offset so walls still push
    // offset bleeds to zero every step, push-out restores what the obstacle needs -xlinka
    private const float LeanAllowance = 0.4f;
    private const float LeanBleedRate = 0.6f;
    private const float LeanStillSpeed = 0.05f;
    private const float HeadProbeRadius = 0.12f;
    private float3 _leanOffset;
    private PhysicsShapeQueryParameters3D? _headProbe;
    private PhysicsGetRestInfoResult3D? _headContact;
    private SphereShape3D? _headProbeShape;
    private float _headProbeScale = float.NaN;

    private Lumora.Core.Slot? _floorSlot;
    private readonly List<MovementModifier> _floorModifiers = new();
    private float3 _floorContactPos;
    private float3 _floorContactNormal;

    // GROUND
    // traction, support, step-up and glue all against the bodys own up, every length times the users scale
    // glue is the floor snap, ground this close under the feet keeps the body. sliding steers at the sliding pace
    // with this much pull, the sliding force over a ten kilo body -xlinka
    private const float GlueDepth = 0.1f;
    private const float SlideControlAcceleration = 5f;
    private const float StepLeastLift = 0.01f;
    private bool _steppingUp;
    private bool _sliding;
    private bool _unglue;
    private float _lastClimb;
    private float _climbSpeed;
    private float _tractionDeg = float.NaN;
    private float _supportDeg = float.NaN;
    private float _cosTraction = 0.7071f;
    private float _cosSupport = 0.2588f;
    private KinematicCollision3D? _stepHit;
    private Rid _spaceRid;

    // OWN THINGS
    // what the user holds or wears isnt in their way, their capsule and its probes skip it and everyone else still
    // hits it and can stand on it
    // skipped from the first touch, collides again once its not theirs anymore -xlinka
    private readonly List<(Rid Body, GodotObject Collider)> _ownSkipped = new();
    private readonly Dictionary<ulong, Lumora.Core.Slot?> _colliderSlots = new();
    private bool _probeSkipsStale;
    private global::Godot.Collections.Array<Rid>? _probeSkips;
    private int _carriedSeen;

    // GROUND HOLD
    // floors body lands after the characters first step, pain in the arse, so wait for solid ground while the world
    // builds
    // wait adds up over the hooks life, a floor that never arrives costs it once, not every respawn -xlinka
    private const float GroundHoldTimeout = 10f;
    private const float GroundProbeReach = 3f;
    // a solid still on its way this close round the probe can be the real floor under whatever the ray met -xlinka
    private const float PendingFloorReach = 1.5f;
    private const float FloorComingSeconds = 4f;
    private const int GroundProbeTries = 8;
    private bool _groundHold = true;
    private float _groundWaited;
    private float _floorComingWaited;
    private bool _groundWarned;
    private PhysicsRayQueryParameters3D? _groundProbe;
    // filled in place, the dictionary versions made garbage every frame for every person -xlinka
    private PhysicsIntersectRayResult3D? _groundHit;

    private floatQ _bodyStand = floatQ.Identity;

    // root stream carries the position so writes must be SILENT or the root replicates over stream and delta channel,
    // shit show
    // re-checks till found, driver attached during avatar build, then caches -xlinka
    private bool RootIsStreamed()
    {
        if (_rootStreamDriver == null || _rootStreamDriver.IsDestroyed)
            _rootStreamDriver = Owner?.Slot?.GetComponent<StreamedTransform>()!;
        return _rootStreamDriver != null && !_rootStreamDriver.IsDestroyed;
    }

    public CharacterBody3D GodotCharacterBody => _characterBody;

    public override void Initialize()
    {
        base.Initialize();

        _characterBody = new CharacterBody3D();
        _characterBody.Name = $"@CharacterBody3D_{Owner?.Slot?.Name?.Value ?? "Unknown"}";
        // stays in the physics space while its world is in the background, like every body of the world
        _characterBody.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;

        // parent to world root, MoveAndSlide works in world space and the body is re-based from the slot every step
        // so it must not inherit slot transforms too
        Node3D worldRoot = (Owner?.World?.GodotSceneRoot as Node3D)!;
        Node parentNode = (Node)worldRoot ?? attachedNode!;
        parentNode.AddChild(_characterBody);

        _characterBody.GlobalTransform = attachedNode!.GlobalTransform;

        _characterBody.FloorStopOnSlope = true;
        _characterBody.FloorMaxAngle = Mathf.DegToRad(45f);
        _characterBody.WallMinSlideAngle = Mathf.DegToRad(15f);
        // a moving floor is ridden by Ride, not by the body's own platform following
        _characterBody.PlatformFloorLayers = 0u;
        _characterBody.PlatformWallLayers = 0u;

        uint worldBit = WorldHook.GetCollisionBitFor(Owner?.World);
        uint characterBit = WorldHook.GetCharacterCollisionBitFor(Owner?.World);
        // LAYER keeps the world bit so triggers, queries and other characters still find this capsule
        // MASK is the character bit alone, walking stops only against geometry on it. characters carry it so two bump -xlinka
        _characterBody.CollisionLayer = worldBit | characterBit;
        _characterBody.CollisionMask = characterBit;
        (Owner?.World?.Hook as WorldHook)?.RegisterBody(Owner?.Slot, _characterBody.GetRid());

        _currentHeight = Owner!.StandingHeight;
        _targetHeight = Owner.StandingHeight;
        _isCrouching = false;
    }

    public override void ApplyChanges()
    {
        // runtime movement steps from CharacterController.OnUpdate. what lands here is the capsule being refitted by
        // avatar fit or an inspector edit
        // the next step rebuilds the shapes from it
        _shapesDirty = true;
    }

    public void SetSimulationEnabled(bool enabled)
    {
        if (_simulationEnabled == enabled)
            return;
        _simulationEnabled = enabled;
        // whatever held the character, noclip, a seat, world in background, moved the rig itself so a lean or jump
        // pressed before doesnt carry over
        _leanOffset = float3.Zero;
        _rideSlot = null;
        LeaveGround();
        if (!enabled)
        {
            _velocity = Vector3.Zero;
            _jumpRequested = false;
        }
    }

    private void LeaveGround()
    {
        _steppingUp = false;
        _sliding = false;
        _lastClimb = 0f;
        _climbSpeed = 0f;
    }

    public void Simulate(float delta)
    {
        if (_characterBody == null || !_characterBody.IsInsideTree())
            return;

        if (Owner?.Slot == null)
            return;

        // a non-physical module like noclip owns rig movement, gravity/collision stepping would fight it
        if (!_simulationEnabled)
            return;

        // skip physics processing if the world isnt focused, background worlds have ProcessMode.Disabled
        if (Owner.World?.Focus == World.WorldFocus.Background)
            return;

        if (delta <= 0f)
            return;

        var bodyRid = _characterBody.GetRid();
        var spaceRid = PhysicsServer3D.BodyGetSpace(bodyRid);
        if (!spaceRid.IsValid)
            return;
        _spaceRid = spaceRid;

        // shapes follow the collider and user scale, neither changes often, so only refit on a change
        float scale = UserScale();
        if (_shapesDirty || scale != _shapeScale)
        {
            _shapesDirty = false;
            _shapeScale = scale;
            UpdateColliderHeights();
        }
        MeetAgainWhatIsNoLongerOwn();

        var head = Owner.HeadSlot.Target;
        bool hasHead = head != null && !head.IsDestroyed;
        bool stickInput = _moveDirection.LengthSquared() > 1e-6f;
        bool headClear = hasHead && !stickInput && HeadIsClear(spaceRid, head!.GlobalPosition, scale);
        if (!hasHead || stickInput || !headClear)
            _leanOffset = float3.Zero;
        else
            BleedLean(delta);

        Ride(delta);

        // re-base the body from the engine root. with a head reference it stands at the head's ground projection so
        // the collider follows room-scale movement
        var referencePos = ComputeReferencePosition();
        _characterBody.GlobalPosition = new Vector3(referencePos.x, referencePos.y, referencePos.z);
        StandBody();

        if (_groundHold && HoldForGround(spaceRid, delta, scale))
        {
            _velocity = Vector3.Zero;
            _jumpRequested = false;
            _rideSlot = null;
            return;
        }

        StepMovement(delta);
        Mount();

        // write back only the delta from the physics step, collision response, gravity, locomotion
        // head-relative motion already lives in the tracking data so the root must not absorb it twice
        var bodyPos = _characterBody.GlobalPosition;
        var moved = new float3(bodyPos.X, bodyPos.Y, bodyPos.Z) - referencePos;
        if (headClear && !stickInput && _characterBody.IsOnFloor()
            && _steppedHorizontalSpeed <= LeanStillSpeed * scale
            && _rideSlot == null)
        {
            moved = AbsorbLean(moved);
        }
        if (moved.LengthSquared > 1e-12f)
        {
            // root slot ownership rests on the User<->UserRoot link which lags during join
            // without this bypass a joiners own walking write gets silently denied, fucking brilliant -xlinka
            using (Owner.World?.DataModelPermissions?.EnterSystemBypass())
            {
                var newGlobal = Owner.Slot.GlobalPosition + moved;
                if (RootIsStreamed())
                    Owner.Slot.SetGlobalPositionSilently(newGlobal); // root stream is the transport, don't delta it too
                else
                    Owner.Slot.GlobalPosition = newGlobal;
            }
            Owner.World?.UpdateManager?.RegisterHookUpdate(Owner.Slot);
        }
    }

    // floors are judged against the pull and the capsule stands the way the root is turned, so the feet sit on the
    // root's floor whichever way it faces
    private void StandBody()
    {
        var up = Owner.Up;
        _characterBody.UpDirection = new Vector3(up.x, up.y, up.z);
        var stand = Owner.Stand;
        if (stand != _bodyStand)
        {
            _bodyStand = stand;
            _characterBody.GlobalBasis = new Basis(new Quaternion(stand.x, stand.y, stand.z, stand.w));
        }
    }

    private float3 ComputeReferencePosition()
    {
        var root = Owner.Slot;
        var head = Owner.HeadSlot.Target;
        if (head == null || head.IsDestroyed)
            return root.GlobalPosition;

        // head position in root space, projected to the roots ground plane
        var local = root.GlobalPointToLocal(head.GlobalPosition);
        local.y = 0f;
        local += _leanOffset;
        return root.LocalPointToGlobal(local);
    }

    private void BleedLean(float delta)
    {
        float length = _leanOffset.Length;
        float bleed = LeanBleedRate * delta;
        _leanOffset = length <= bleed ? float3.Zero : _leanOffset * ((length - bleed) / length);
    }

    // sideways part of this step's push goes into the lean offset, what doesn't fit and anything vertical still moves
    // the root. root space, where the offset lives
    private float3 AbsorbLean(float3 moved)
    {
        var root = Owner.Slot;
        var local = root.GlobalDirectionToLocal(moved);
        var wanted = _leanOffset + new float3(local.x, 0f, local.z);
        var kept = wanted;
        float length = wanted.Length;
        if (length > LeanAllowance)
            kept = wanted * (LeanAllowance / length);
        _leanOffset = kept;
        var overflow = wanted - kept;
        return root.LocalDirectionToGlobal(new float3(overflow.x, local.y, overflow.z));
    }

    // is the head clear of everything a walking body stops against? the user's own capsule is left out of the query,
    // it stands right under the head
    private bool HeadIsClear(Rid spaceRid, float3 headPosition, float scale)
    {
        RefreshProbeSkips();
        var space = PhysicsServer3D.SpaceGetDirectState(spaceRid);
        if (space == null)
            return false;

        if (_headProbe == null || _headProbeShape == null)
        {
            _headProbeShape = new SphereShape3D();
            _headProbe = new PhysicsShapeQueryParameters3D
            {
                Shape = _headProbeShape,
                CollideWithAreas = false,
                CollideWithBodies = true,
                Exclude = ProbeSkips(),
            };
        }
        if (scale != _headProbeScale)
        {
            _headProbeScale = scale;
            _headProbeShape.Radius = HeadProbeRadius * scale;
        }
        _headProbe.CollisionMask = _characterBody.CollisionMask;
        _headProbe.Transform = new Transform3D(Basis.Identity, new Vector3(headPosition.x, headPosition.y, headPosition.z));

        _headContact ??= new PhysicsGetRestInfoResult3D();
        return !space.GetRestInfoInto(_headProbe, _headContact);
    }

    private bool HoldForGround(Rid spaceRid, float delta, float scale)
    {
        var worldHook = Owner.World?.Hook as WorldHook;
        if (worldHook != null)
            worldHook.GroundHeld = false;
        var world = Owner.World;
        bool building = world != null
            && (worldHook?.PendingSolidCount > 0 || world.IsDrainingArrival || world.IsLoading);

        // Keep waiting briefly if a nearby solid has no shape yet: a ray may hit a rug while the floor mesh loads. Bound the wait so broken meshes cannot pin the user. - xlinka
        if (GroundNear(spaceRid, scale, out var probeFrom, out var probeTo))
        {
            bool floorComing = building && worldHook != null && _floorComingWaited < FloorComingSeconds
                && worldHook.PendingSolidNear(probeFrom, probeTo, PendingFloorReach * scale);
            if (!floorComing)
            {
                _groundHold = false;
                return false;
            }
            _floorComingWaited += delta;
        }
        if (building && _groundWaited < GroundHoldTimeout)
        {
            _groundWaited += delta;
            if (worldHook != null)
                worldHook.GroundHeld = true;
            return true;
        }

        _groundHold = false;
        if (building && !_groundWarned)
        {
            _groundWarned = true;
            LumoraLogger.Warn($"CharacterControllerHook: no ground under '{Owner.Slot.SlotName.Value}' after {GroundHoldTimeout:0} s with the world still building, letting go");
        }
        return false;
    }

    // along the pull from the capsule middle to a little under the feet, against what a walking body stops on.
    // ground further down doesn't count while the world builds, so a spawn platform still loading gets a chance to land first
    // only ground a body stays up on counts, a capsule or anything of the users own isnt, it goes with them -xlinka
    private bool GroundNear(Rid spaceRid, float scale, out Vector3 from, out Vector3 to)
    {
        var feet = _characterBody.GlobalPosition;
        var up = _characterBody.UpDirection;
        from = feet + up * (0.9f * scale);
        to = feet - up * (GroundProbeReach * scale);

        RefreshProbeSkips();
        var space = PhysicsServer3D.SpaceGetDirectState(spaceRid);
        if (space == null)
            return false;
        _groundProbe ??= new PhysicsRayQueryParameters3D
        {
            CollideWithAreas = false,
            CollideWithBodies = true,
            Exclude = ProbeSkips(),
        };
        _groundProbe.CollisionMask = _characterBody.CollisionMask;
        _groundProbe.From = from;
        _groundProbe.To = to;

        var hit = _groundHit ??= new PhysicsIntersectRayResult3D();
        global::Godot.Collections.Array<Rid>? passed = null;
        bool found = false;
        for (int tries = 0; tries < GroundProbeTries; tries++)
        {
            if (!space.IntersectRayInto(_groundProbe, hit))
                break;
            var collider = hit.Collider;
            if (collider is not CharacterBody3D && !IsOwn(collider))
            {
                found = true;
                break;
            }
            passed ??= ProbeSkips();
            passed.Add(hit.ColliderRid);
            _groundProbe.Exclude = passed;
        }
        if (passed != null)
            _groundProbe.Exclude = ProbeSkips();
        return found;
    }

    // against what a walking body stops on, its own capsule left out
    private bool RayHits(Rid spaceRid, Vector3 from, Vector3 to)
    {
        RefreshProbeSkips();
        var space = PhysicsServer3D.SpaceGetDirectState(spaceRid);
        if (space == null)
            return false;

        if (_groundProbe == null)
        {
            _groundProbe = new PhysicsRayQueryParameters3D
            {
                CollideWithAreas = false,
                CollideWithBodies = true,
                Exclude = ProbeSkips(),
            };
        }
        _groundProbe.CollisionMask = _characterBody.CollisionMask;
        _groundProbe.From = from;
        _groundProbe.To = to;

        _groundHit ??= new PhysicsIntersectRayResult3D();
        return space.IntersectRayInto(_groundProbe, _groundHit);
    }

    private float UserScale()
    {
        float y = Owner?.Slot?.GlobalScale.y ?? 1f;
        if (float.IsNaN(y) || float.IsInfinity(y))
            return 1f;
        return Mathf.Clamp(Mathf.Abs(y), 0.01f, 100f);
    }

    private void StepMovement(float delta)
    {
        float scale = UserScale();
        if (Owner.Flying)
        {
            LeaveGround();
            _standingOn = null;
            StepFlying(delta, scale);
            return;
        }

        if (Mathf.Abs(_currentHeight - _targetHeight) > 0.01f)
        {
            _currentHeight = Mathf.MoveToward(_currentHeight, _targetHeight, Owner.CrouchTransitionSpeed * delta);
            UpdateColliderHeights();
        }

        ApplySlopes();
        var up = _characterBody.UpDirection;
        bool wasStepping = _steppingUp;
        bool traction = _characterBody.IsOnFloor() || wasStepping;
        bool sliding = !traction && _sliding;
        float walkSpeed = (_isCrouching ? Owner.CrouchSpeed : Owner.Speed) * scale;
        if (!_isCrouching && Owner.IsSprinting)
            walkSpeed *= Owner.SprintMultiplier;
        float jumpSpeed = 0f;
        if (_jumpRequested && traction)
            jumpSpeed = ApplySurfaceParameter(MovementParameter.WalkJumpSpeed, Owner.JumpSpeed * scale);
        else if (_jumpRequested && sliding)
            jumpSpeed = ApplySurfaceParameter(MovementParameter.SlideJumpSpeed, Finite(Owner.SlideJumpSpeed.Value, 0f) * scale);
        var step = new CharacterMotion.Step
        {
            Velocity = new float3(_velocity.X, _velocity.Y, _velocity.Z),
            Move = new float3(_moveDirection.X, _moveDirection.Y, _moveDirection.Z),
            Frame = Owner.UpFrame,
            OnFloor = traction,
            Sliding = sliding,
            Weightless = Owner.Weightless,
            Pull = Owner.Pull.Length * scale,
            WalkSpeed = traction ? ApplySurfaceParameter(MovementParameter.WalkSpeed, walkSpeed) : walkSpeed,
            StopSpeed = Owner.Speed * scale,
            AirSpeed = Owner.AirSpeed * scale,
            AirAcceleration = AirControlAcceleration * scale,
            SlideSpeed = ApplySurfaceParameter(MovementParameter.SlideSpeed, Finite(Owner.SlideSpeed.Value, 0f) * scale),
            SlideAcceleration = SlideControlAcceleration * scale,
            JumpSpeed = jumpSpeed,
            JumpBuffer = JumpBufferSeconds,
            JumpRequested = _jumpRequested,
            JumpAge = _jumpRequestAge,
        };
        CharacterMotion.Advance(ref step, delta);
        _velocity = new Vector3(step.Velocity.x, step.Velocity.y, step.Velocity.z);
        _jumpRequested = step.JumpRequested;
        _jumpRequestAge = step.JumpAge;
        _steppedHorizontalSpeed = step.PlanarSpeed;

        var start = _characterBody.GlobalPosition;
        var planned = _velocity;
        var wish = Planar(_moveDirection, up);
        bool walking = wish.LengthSquared() > 1e-6f;
        var wishDir = walking ? wish.Normalized() : Vector3.Zero;
        _characterBody.FloorSnapLength = GlueReach(wasStepping, wishDir, scale, delta);
        _characterBody.Velocity = _velocity;
        _characterBody.MoveAndSlide();
        _velocity = _characterBody.Velocity;
        SkipOwnTouched(start, planned);

        // push rigid bodies we hit, find the ground under the body and what blocks the walk
        Node? groundNode = null;
        Rid groundBody = default;
        float groundFacing = float.NegativeInfinity;
        bool supported = false;
        float blockInto = 0f;
        var blockNormal = Vector3.Zero;
        bool blockIsPerson = false;
        GodotObject? blockCollider = null;
        int collisionCount = _characterBody.GetSlideCollisionCount();
        for (int i = 0; i < collisionCount; i++)
        {
            // GetSlideCollision makes a fresh wrapper every bloody call so dispose it here every step instead of
            // leaving it to the finalizer
            using var collision = _characterBody.GetSlideCollision(i);
            var collider = collision.GetCollider();
            var hitBody = collision.GetColliderRid();
            var normal = collision.GetNormal();
            if (collider is RigidBody3D || (hitBody.IsValid && PhysicsServer3D.BodyGetMode(hitBody) == PhysicsServer3D.BodyMode.Rigid))
            {
                var pushForce = -normal * Owner.Speed * 0.5f;
                PhysicsServer3D.BodyApplyCentralImpulse(hitBody, pushForce - up * pushForce.Dot(up));
            }

            float facing = normal.Dot(up);
            if (facing >= _cosSupport)
            {
                supported = true;
                if (facing > groundFacing && collider is Node colliderNode)
                {
                    groundFacing = facing;
                    groundNode = colliderNode;
                    groundBody = hitBody;
                    var pos = collision.GetPosition();
                    _floorContactPos = new float3(pos.X, pos.Y, pos.Z);
                    _floorContactNormal = new float3(normal.X, normal.Y, normal.Z);
                }
            }
            if (walking && facing < _cosTraction)
            {
                float into = normal.Dot(wishDir);
                if (into < blockInto)
                {
                    blockInto = into;
                    blockNormal = normal;
                    blockIsPerson = collider is CharacterBody3D;
                    blockCollider = collider;
                }
            }
        }
        var groundSlot = groundNode != null ? ResolveSlotFromCollider(groundNode) : null;
        SetFloorSurface(groundSlot);
        _standingOn = groundSlot;
        _standingOnBody = groundBody;
        _standingOnPerson = groundNode is CharacterBody3D;

        // another user in the way is never a step, nor anything of theirs, a box they hold would lift them forever -xlinka
        _steppingUp = blockInto < 0f && !blockIsPerson && !IsOwn(blockCollider) && StepUp(blockNormal, wishDir, start, planned, delta, scale);
        if (wasStepping && !_steppingUp)
            EndStep(scale);
        _sliding = !_steppingUp && !_characterBody.IsOnFloor() && supported;
    }

    private static Vector3 Planar(Vector3 v, Vector3 up) => v - up * v.Dot(up);

    private bool IsOwn(GodotObject? collider)
        => SlotOf(collider) is { IsDestroyed: false } slot && ReferenceEquals(slot.ActiveUserRoot?.Slot, Owner.Slot);

    // a body's slot never changes, so it is looked up once per body -xlinka
    private Lumora.Core.Slot? SlotOf(GodotObject? collider)
    {
        if (collider is not Node node || !GodotObject.IsInstanceValid(node))
            return null;
        ulong id = node.GetInstanceId();
        if (_colliderSlots.TryGetValue(id, out var slot) && slot is not { IsDestroyed: true })
            return slot;
        if (_colliderSlots.Count >= 512)
            _colliderSlots.Clear();
        slot = ResolveSlotFromCollider(node);
        _colliderSlots[id] = slot;
        return slot;
    }

    // something of the users own got touched for the first time this step, skip it from now on and redo the step from
    // its start so it never pushed them -xlinka
    private void SkipOwnTouched(Vector3 start, Vector3 planned)
    {
        bool skipped = false;
        int count = _characterBody.GetSlideCollisionCount();
        for (int i = 0; i < count; i++)
        {
            using var collision = _characterBody.GetSlideCollision(i);
            var collider = collision.GetCollider();
            var rid = collision.GetColliderRid();
            if (!rid.IsValid || !IsOwn(collider))
                continue;
            PhysicsServer3D.BodyAddCollisionException(_characterBody.GetRid(), rid);
            _ownSkipped.Add((rid, collider));
            skipped = true;
        }
        if (!skipped)
            return;
        _probeSkipsStale = true;
        _characterBody.GlobalPosition = start;
        _characterBody.Velocity = planned;
        _characterBody.MoveAndSlide();
        _velocity = _characterBody.Velocity;
    }

    // dropped, taken off or gone, theirs to walk into again -xlinka
    private void MeetAgainWhatIsNoLongerOwn()
    {
        for (int i = _ownSkipped.Count - 1; i >= 0; i--)
        {
            var (rid, collider) = _ownSkipped[i];
            if (GodotObject.IsInstanceValid(collider) && IsOwn(collider))
                continue;
            PhysicsServer3D.BodyRemoveCollisionException(_characterBody.GetRid(), rid);
            _ownSkipped.RemoveAt(i);
            _probeSkipsStale = true;
        }
        if (Owner.World?.Hook is WorldHook world && world.Bodies.CarriedVersion != _carriedSeen)
        {
            _carriedSeen = world.Bodies.CarriedVersion;
            _probeSkipsStale = true;
        }
    }

    // one list refilled every time, a query copies it when its handed over -xlinka
    private global::Godot.Collections.Array<Rid> ProbeSkips()
    {
        var skips = _probeSkips ??= new global::Godot.Collections.Array<Rid>();
        skips.Clear();
        skips.Add(_characterBody.GetRid());
        foreach (var (rid, _) in _ownSkipped)
            skips.Add(rid);
        // a body held by its physics sits out in the world, without this you bump into what you carry
        if (Owner.World?.Hook is WorldHook world && world.Bodies.Carried.Count > 0)
        {
            foreach (var body in world.Bodies.Carried)
            {
                if (body.BodyRid.IsValid && body.CarriedBy(Owner.World.LocalUser))
                    skips.Add(body.BodyRid);
            }
        }
        return skips;
    }

    private void RefreshProbeSkips()
    {
        if (!_probeSkipsStale)
            return;
        _probeSkipsStale = false;
        if (_headProbe != null)
            _headProbe.Exclude = ProbeSkips();
        if (_groundProbe != null)
            _groundProbe.Exclude = ProbeSkips();
    }

    private static float Finite(float value, float fallback) => float.IsFinite(value) ? value : fallback;

    // slopes from the user and the ground they last stood on. traction is the floor the body walks on, support is
    // what it stands against and slides down -xlinka
    private void ApplySlopes()
    {
        float traction = Mathf.Clamp(ApplySurfaceParameter(MovementParameter.WalkableSlope,
            Finite(Owner.WalkableSlope.Value, 45f)), 0f, 89f);
        float support = Mathf.Clamp(ApplySurfaceParameter(MovementParameter.StandableSlope,
            Finite(Owner.StandableSlope.Value, 75f)), traction, 90f);
        if (traction != _tractionDeg)
        {
            _tractionDeg = traction;
            _cosTraction = Mathf.Cos(Mathf.DegToRad(traction));
            _characterBody.FloorMaxAngle = Mathf.DegToRad(traction);
        }
        if (support != _supportDeg)
        {
            _supportDeg = support;
            _cosSupport = Mathf.Cos(Mathf.DegToRad(support));
        }
    }

    private bool Glued() => ApplySurfaceParameter(MovementParameter.GroundHoldForce, Finite(Owner.GroundHoldForce.Value, 0f)) > 0f;

    // how far down the ground still holds the body this step. let go while a step lifts it, for the step after a push,
    // and at an edge it walks off over with nothing under the feet -xlinka
    private float GlueReach(bool stepping, Vector3 wishDir, float scale, float delta)
    {
        bool unglue = _unglue;
        _unglue = false;
        if (stepping || unglue || !Glued())
            return 0f;
        float reach = GlueDepth * scale;
        if (wishDir == Vector3.Zero || !_characterBody.IsOnFloor() || wishDir.Dot(_characterBody.GetFloorNormal()) <= 0.25f)
            return reach;
        float depth = Finite(Owner.LedgeDepth.Value, 0f) * scale;
        if (!(depth > 0f))
            return reach;
        var up = _characterBody.UpDirection;
        var feet = _characterBody.GlobalPosition + Planar(_velocity, up) * delta;
        return RayHits(_spaceRid, feet + up * reach, feet - up * depth) ? reach : 0f;
    }

    // whats in the walks way gets walked up when the body lifted by the step height could go on past it
    // the part of the walk this step couldnt make goes up along it instead at the walking pace, so a ledge is a quick
    // climb not a jump
    // a wall or a lip goes straight up, a slope along itself. a jump rising faster is left alone -xlinka
    private bool StepUp(Vector3 normal, Vector3 wishDir, Vector3 start, Vector3 planned, float delta, float scale)
    {
        float height = Finite(Owner.StepHeight.Value, 0f) * scale;
        if (!(height > 0f))
            return false;
        var up = _characterBody.UpDirection;
        float pace = Planar(planned, up).Length();
        if (planned.Dot(up) > pace + 0.01f * scale)
            return false;

        _stepHit ??= new KinematicCollision3D();
        var from = _characterBody.GlobalTransform;
        float lift = height;
        if (_characterBody.TestMove(from, up * height, _stepHit))
            lift = _stepHit.GetTravel().Dot(up);
        if (lift < StepLeastLift * scale)
            return false;
        float check = Mathf.Max(Finite(Owner.StepReach.Value, 0f), 0f) * scale;
        if (check > 0f && _characterBody.TestMove(new Transform3D(from.Basis, from.Origin + up * lift), wishDir * check, _stepHit))
            return false;

        float facing = normal.Dot(up);
        var face = facing < 0f ? (normal - up * facing).Normalized() : normal;
        var climb = wishDir * face.Dot(up) - up * face.Dot(wishDir);
        float made = Mathf.Max((_characterBody.GlobalPosition - start).Dot(wishDir), 0f);
        float left = Mathf.Min(pace * delta - made, lift);
        _lastClimb = 0f;
        if (left > 0f && climb.LengthSquared() > 1e-8f)
        {
            var before = _characterBody.GlobalPosition;
            MoveAlong(climb.Normalized() * left);
            _lastClimb = Mathf.Max((_characterBody.GlobalPosition - before).Dot(up), 0f);
        }
        _climbSpeed = _lastClimb / delta;
        // the step holds the body up like the ground would, whatever it was falling at goes -xlinka
        _velocity -= up * _velocity.Dot(up);
        return true;
    }

    // the body along a motion, sliding along what it meets, a few times at most -xlinka
    private void MoveAlong(Vector3 motion)
    {
        for (int i = 0; i < 3 && motion.LengthSquared() > 1e-10f; i++)
        {
            var from = _characterBody.GlobalTransform;
            if (!_characterBody.TestMove(from, motion, _stepHit))
            {
                _characterBody.GlobalPosition = from.Origin + motion;
                return;
            }
            _characterBody.GlobalPosition = from.Origin + _stepHit!.GetTravel();
            motion = _stepHit.GetRemainder().Slide(_stepHit.GetNormal());
        }
    }

    // the step is over, what the lift was doing goes on into the walk when asked and the body comes down onto the top
    // it climbed, no further than it last rose plus the usual hold -xlinka
    private void EndStep(float scale)
    {
        var up = _characterBody.UpDirection;
        if (Owner.StopRiseAfterStep.Value && _climbSpeed > 0f)
        {
            var planar = Planar(_velocity, up);
            float pace = planar.Length();
            if (pace > 1e-4f)
                _velocity += planar * (_climbSpeed / pace);
        }
        if (!_characterBody.IsOnFloor() && Glued())
        {
            float keep = _characterBody.FloorSnapLength;
            _characterBody.FloorSnapLength = _lastClimb + GlueDepth * scale;
            _characterBody.ApplyFloorSnap();
            _characterBody.FloorSnapLength = keep;
        }
        _lastClimb = 0f;
        _climbSpeed = 0f;
    }

    private const float FlyAcceleration = 50f;

    private void StepFlying(float delta, float scale)
    {
        _jumpRequested = false;
        float speed = Owner.AirSpeed * scale;
        if (Owner.IsSprinting)
            speed *= Owner.SprintMultiplier;
        var target = _moveDirection.LengthSquared() > 1e-6f ? _moveDirection * speed : Vector3.Zero;
        _velocity = _velocity.MoveToward(target, FlyAcceleration * scale * delta);
        _steppedHorizontalSpeed = new Vector2(_velocity.X, _velocity.Z).Length();
        var start = _characterBody.GlobalPosition;
        var planned = _velocity;
        _characterBody.Velocity = _velocity;
        _characterBody.MoveAndSlide();
        _velocity = _characterBody.Velocity;
        SkipOwnTouched(start, planned);
    }

    // carry the previous ground-contact point and rotate around the users up axis - xlinka
    // Godots platform following reads velocity one step late and lets users slip - xlinka
    private Lumora.Core.Slot? _standingOn;
    private Rid _standingOnBody;
    private bool _standingOnPerson;
    private Lumora.Core.Slot? _rideSlot;
    private float3 _ridePosition;
    private floatQ _rideRotation = floatQ.Identity;
    private Vector3 _rideVelocity;

    private void Ride(float delta)
    {
        var floor = _rideSlot;
        if (floor == null)
            return;
        var root = Owner.Slot;
        if (floor.IsDestroyed || !floor.IsActive || !_characterBody.IsOnFloor() || root.IsDescendantOf(floor))
        {
            _rideSlot = null;
            return;
        }
        var position = floor.GlobalPosition;
        var rotation = floor.GlobalRotation;
        var turn = rotation * _rideRotation.Inverse;
        var up = Owner.Up;
        float along = turn.x * up.x + turn.y * up.y + turn.z * up.z;
        var spin = floatQ.AxisAngleRad(up, 2f * System.MathF.Atan2(along, turn.w));
        var feet = ComputeReferencePosition();
        var carried = position + turn * (feet - _ridePosition);
        var moved = carried - feet;
        _ridePosition = position;
        _rideRotation = rotation;
        bool turned = System.MathF.Abs(along) > 1e-7f;
        if (moved.LengthSquared < 1e-12f && !turned)
        {
            _rideVelocity = Vector3.Zero;
            return;
        }
        _rideVelocity = delta > 0f ? new Vector3(moved.x, moved.y, moved.z) / delta : Vector3.Zero;
        var rootPosition = carried + spin * (root.GlobalPosition - feet);
        using (Owner.World?.DataModelPermissions?.EnterSystemBypass())
        {
            if (RootIsStreamed())
            {
                root.SetGlobalPositionSilently(rootPosition);
                if (turned)
                    root.SetGlobalRotationSilently((spin * root.GlobalRotation).Normalized);
            }
            else
            {
                root.GlobalPosition = rootPosition;
                if (turned)
                    root.GlobalRotation = (spin * root.GlobalRotation).Normalized;
            }
        }
        Owner.World?.UpdateManager?.RegisterHookUpdate(root);
    }

    // what this step stood on becomes what the next one rides, if it moves. stepping off a moving one keeps its speed so
    // a jump off a lift carries on with it
    private void Mount()
    {
        var floor = _characterBody.IsOnFloor() && !_standingOnPerson ? _standingOn : null;
        if (floor != null && (floor.IsDestroyed || !_standingOnBody.IsValid || IsOwn(floor)
            || PhysicsServer3D.BodyGetMode(_standingOnBody) == PhysicsServer3D.BodyMode.Static))
            floor = null;
        if (ReferenceEquals(floor, _rideSlot))
            return;
        if (floor == null && _rideSlot != null && !_characterBody.IsOnFloor())
            _velocity += _rideVelocity;
        _rideSlot = floor;
        _rideVelocity = Vector3.Zero;
        if (floor != null)
        {
            _ridePosition = floor.GlobalPosition;
            _rideRotation = floor.GlobalRotation;
        }
    }

    private bool IsOwn(Lumora.Core.Slot slot) => ReferenceEquals(slot.ActiveUserRoot?.Slot, Owner.Slot);

    private void SetFloorSurface(Lumora.Core.Slot? slot)
    {
        // keep the last ground while airborne so a jump keeps the launch surfaces parameters
        if (slot == null || ReferenceEquals(slot, _floorSlot))
            return;

        _floorSlot = slot;
        _floorModifiers.Clear();
        foreach (var modifier in slot.GetComponents<MovementModifier>())
            _floorModifiers.Add(modifier);
    }

    private float ApplySurfaceParameter(MovementParameter parameter, float value)
    {
        if (_floorModifiers.Count == 0 || _floorSlot == null || _floorSlot.IsDestroyed)
            return value;
        for (int i = 0; i < _floorModifiers.Count; i++)
        {
            var modifier = _floorModifiers[i];
            if (modifier != null && !modifier.IsDestroyed && modifier.Enabled && modifier.Parameter.Value == parameter)
            {
                modifier.ComputeParameter(ref value, in _floorContactPos, in _floorContactNormal);
                break;
            }
        }
        return value;
    }

    private Lumora.Core.Slot? ResolveSlotFromCollider(Node? collider)
    {
        var node = collider;
        while (node != null && GodotObject.IsInstanceValid(node))
        {
            if (SlotRefMeta.TryRead(node, out var id))
            {
                return Owner?.World?.ReferenceController?.GetObjectOrNull(id) as Lumora.Core.Slot;
            }
            node = node.GetParent();
        }
        return null;
    }

    public void SetMovementDirection(float3 direction)
    {
        _moveDirection = new Vector3(direction.x, direction.y, direction.z);
    }

    public void RequestJump()
    {
        _jumpRequested = true;
        _jumpRequestAge = 0f;
    }

    public void Teleport(float3 position)
    {
        _velocity = Vector3.Zero;
        _leanOffset = float3.Zero;
        _rideSlot = null;
        _groundHold = true;
        LeaveGround();
        if (_characterBody != null)
            _characterBody.GlobalPosition = new Vector3(position.x, position.y, position.z);
        if (Owner?.Slot != null)
        {
            // engine movement not a user edit, bypass the gate or a teleport in the join ownership-lag window gets
            // silently fucking denied -xlinka
            using (Owner.World?.DataModelPermissions?.EnterSystemBypass())
            {
                if (RootIsStreamed())
                    Owner.Slot.SetGlobalPositionSilently(position); // root stream is the transport, don't delta it too
                else
                    Owner.Slot.GlobalPosition = position;
            }
            Owner.World?.UpdateManager?.RegisterHookUpdate(Owner.Slot);
        }
    }

    // walking ground, or a step being walked up -xlinka
    public bool IsOnFloor()
    {
        return _characterBody != null && (_characterBody.IsOnFloor() || _steppingUp);
    }

    public float3 Velocity => new(_velocity.X, _velocity.Y, _velocity.Z);

    // push from outside like a script or a launcher. the step starts from it, upward leaves the floor and on the
    // ground the usual traction brakes the along-ground part
    public void SetVelocity(float3 velocity)
    {
        var next = new Vector3(velocity.x, velocity.y, velocity.z);
        // a push lets go of the ground for a step so a launch along it isnt held down -xlinka
        if ((next - _velocity).LengthSquared() > 1e-6f)
            _unglue = true;
        _velocity = next;
    }

    public void SetCrouching(bool crouching)
    {
        if (_isCrouching == crouching)
            return;

        _isCrouching = crouching;
        _targetHeight = crouching ? Owner.CrouchHeight : Owner.StandingHeight;
        LumoraLogger.Debug($"CharacterControllerHook: Crouch={crouching}, TargetHeight={_targetHeight}");
    }

    private void UpdateColliderHeights()
    {
        float scale = UserScale();
        float standing = Mathf.Max(Owner.StandingHeight, 0.01f);
        float share = Mathf.Clamp(_currentHeight / standing, 0.05f, 1f);

        foreach (var kvp in _collisionShapes)
        {
            var collider = kvp.Key;
            var shape = kvp.Value;
            if (collider == null || collider.IsDestroyed || shape == null || !GodotObject.IsInstanceValid(shape))
                continue;

            var offset = collider.Offset.Value;
            switch (collider)
            {
                case CapsuleCollider capCollider when shape.Shape is CapsuleShape3D capsule:
                    {
                        float full = Mathf.Max(capCollider.Height.Value, 0.01f);
                        float height = full * share;
                        float radius = Mathf.Min(Mathf.Max(capCollider.Radius.Value, 0.001f), height * 0.5f);
                        capsule.Radius = radius * scale;
                        capsule.Height = height * scale;

                        // CapsuleShape3D is CENTRE-anchored of course, shrinking lifts the bottom so gravity sinks the
                        // user root under the ground -xlinka
                        float centerDrop = (full - height) * 0.5f;
                        shape.Position = new Vector3(offset.x, offset.y - centerDrop, offset.z) * scale;
                        break;
                    }
                case BoxCollider box when shape.Shape is BoxShape3D boxShape:
                    {
                        float3 size = box.Size.Value * scale;
                        boxShape.Size = new Vector3(size.x, size.y, size.z);
                        shape.Position = new Vector3(offset.x, offset.y, offset.z) * scale;
                        break;
                    }
                case SphereCollider sphere when shape.Shape is SphereShape3D sphereShape:
                    {
                        sphereShape.Radius = sphere.Radius.Value * scale;
                        shape.Position = new Vector3(offset.x, offset.y, offset.z) * scale;
                        break;
                    }
            }
        }
    }

    public void AddColliderShape(Collider collider)
    {
        if (_collisionShapes.ContainsKey(collider))
            return;

        if (_characterBody == null)
        {
            LumoraLogger.Error("CharacterControllerHook: _characterBody is null!");
            return;
        }

        CollisionShape3D collisionShape = new CollisionShape3D();
        collisionShape.Name = $"Shape_{collider.GetType().Name}";

        switch (collider)
        {
            case BoxCollider box:
                float3 size = box.Size.Value;
                collisionShape.Shape = new BoxShape3D { Size = new Vector3(size.x, size.y, size.z) };
                break;
            case CapsuleCollider capsule:
                collisionShape.Shape = new CapsuleShape3D { Height = capsule.Height.Value, Radius = capsule.Radius.Value };
                break;
            case SphereCollider sphere:
                collisionShape.Shape = new SphereShape3D { Radius = sphere.Radius.Value };
                break;
            default:
                LumoraLogger.Warn($"CharacterControllerHook: Unknown collider type {collider.GetType().Name}");
                break;
        }

        var offset = collider.Offset.Value;
        collisionShape.Position = new Vector3(offset.x, offset.y, offset.z);

        _characterBody.AddChild(collisionShape);
        _collisionShapes[collider] = collisionShape;
        _shapesDirty = true;
    }

    public void RemoveColliderShape(Collider collider)
    {
        if (_collisionShapes.TryGetValue(collider, out CollisionShape3D? shape))
        {
            shape?.QueueFree();
            _collisionShapes.Remove(collider);
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (_characterBody != null && GodotObject.IsInstanceValid(_characterBody))
        {
            (Owner?.World?.Hook as WorldHook)?.UnregisterBody(Owner?.Slot, _characterBody.GetRid());
        }
        if (!destroyingWorld && _characterBody != null && GodotObject.IsInstanceValid(_characterBody))
        {
            _characterBody.QueueFree();
        }

        _characterBody = null!;
        _collisionShapes.Clear();

        base.Destroy(destroyingWorld);
    }
}
