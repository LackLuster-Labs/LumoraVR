// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// the hooks own the collision shapes, this side owns the synced data and registry membership
[ComponentCategory("Physics/Colliders")]
public abstract class Collider : ImplementableComponent
{
    // SYNC FIELDS

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;
    public readonly Sync<ColliderType> Type;
    [Quantity(typeof(MassKind))]
    public readonly Sync<float> Mass;
    [OldName("CharacterCollider")]
    public readonly Sync<bool> CharacterSolid;
    [OldName("IgnoreRaycasts")]
    public readonly Sync<bool> SkipRaycasts;

    // friction 0 is ice. on contact the lower friction holds and bounces add, to 1 at most
    // the engine keeps one of each per body so colliders take lowest friction and highest bounce. walking ignores both -xlinka
    public readonly Sync<float> Friction;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Bounce;

    // physics engine reads negative friction as this-one-wins and negative bounce as absorbing, daft, so both stop at
    // zero
    // bounce stops at 1, the engine clamps the pair past it. not a number gets the default -xlinka
    public float SurfaceFriction => float.IsFinite(Friction.Value) ? MathF.Max(0f, Friction.Value) : 1f;
    public float SurfaceBounce => float.IsFinite(Bounce.Value) ? System.Math.Clamp(Bounce.Value, 0f, 1f) : 0f;

    // STATE

    protected IColliderOwner _owner = null!;
    protected bool _shapeChanged = true;
    private int _ownerSearches;

    public IColliderOwner ColliderOwner => _owner;

    // nearest rigid body at or above this slot that carries this shape, solid colliders only. null means the collider
    // is its own body
    public RigidBody? Body
    {
        get => _body;
        internal set
        {
            _body = value;
            WatchMoves();
        }
    }

    private RigidBody? _body;

    public bool IsSolid => Type.Value is ColliderType.Static or ColliderType.Active;

    // a tool never stands people or pushes them, whatever its colliders say. grabs and beams still find it - xlinka
    public bool StopsCharacters => CharacterSolid.Value && !Interaction.ToolItem.Carries(Slot);

    // local bounds offset after the owner's postprocess
    public float3 LocalBoundsOffset
    {
        get
        {
            float3 offset = Offset.Value;
            _owner?.PostprocessBoundsOffset(ref offset);
            return offset;
        }
    }

    // INITIALIZATION

    public Collider()
    {
        Offset = new Sync<float3>(this, float3.Zero);
        Type = new Sync<ColliderType>(this, ColliderType.Static);
        Mass = new Sync<float>(this, 1.0f);
        CharacterSolid = new Sync<bool>(this, false);
        SkipRaycasts = new Sync<bool>(this, false);
        Friction = new Sync<float>(this, 1f);
        Bounce = new Sync<float>(this, 0f);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        // registry so raycasts don't walk the whole tree -xlinka
        World?.RegisterCollider(this);

        Offset.OnChanged += _ => RunApplyChanges();
        Type.OnChanged += _ =>
        {
            RigidBody.Above(Slot)?.MarkCollidersDirty();
            RunApplyChanges();
        };
        Mass.OnChanged += _ => RunApplyChanges();
        CharacterSolid.OnChanged += _ => RunApplyChanges();
        SkipRaycasts.OnChanged += _ => RunApplyChanges();
        Friction.OnChanged += _ => RunApplyChanges();
        Bounce.OnChanged += _ => RunApplyChanges();
        // resync on any world transform change, own move, ancestor move or scale, coalesced to once per frame
        // per-field local hooks miss ancestor moves and scale
        WatchMoves();
        // the body lives under the world root, not the slot, so a deactivated slot stays solid and takes a laser
        // until the hook updates -xlinka
        Slot.ActiveChanged += OnSlotActiveChanged;

        SearchForOwner();
        RunApplyChanges();
    }

    // OWNER

    private void SearchForOwner()
    {
        if (IsDestroyed || _owner != null || Type.Value != ColliderType.CharacterOnly)
            return;

        foreach (var component in Slot.Components)
        {
            if (component is IColliderOwner owner)
            {
                _owner = owner;
                _owner.OnColliderAdded(this);
                LumoraLogger.Debug($"Collider: found owner {_owner.GetType().Name} on its slot after {_ownerSearches} retries");
                return;
            }
        }

        if (_ownerSearches++ < 3)
            World?.RunInUpdates(1, SearchForOwner);
        else
            LumoraLogger.Warn($"Collider: No IColliderOwner found in same slot '{Slot.SlotName.Value}' for CharacterController collider");
    }

    private bool _watchingMoves;

    private void WatchMoves()
    {
        if (Slot == null)
            return;
        bool watch = !IsDestroyed && !(_body != null && ReferenceEquals(_body.Slot, Slot));
        if (!watch)
        {
            if (_watchingMoves)
                Slot.WorldTransformChanged -= OnSlotTransformChanged;
            _watchingMoves = false;
            LeavePass();
            SyncQueryCount();
            return;
        }
        if (!_watchingMoves && _passRoot == null)
        {
            _watchingMoves = true;
            Slot.WorldTransformChanged += OnSlotTransformChanged;
        }
        SyncQueryCount();
    }

    // count moved colliders for same-frame casts unless their rigid body handles placement
    // only the local users avatar-pass colliders count here cos remote bone motion mustnt bypass the bloody schedule - xlinka
    private bool _queryCounted;

    private void SyncQueryCount()
    {
        bool onLocalPass = _passRoot != null && ReferenceEquals(_passRoot, World?.LocalUser?.Root?.Slot);
        bool want = (_watchingMoves || onLocalPass) && _body == null && !IsDestroyed;
        if (want == _queryCounted || Slot == null)
            return;
        _queryCounted = want;
        Slot.QueryColliders += want ? 1 : -1;
    }

    // a character shape lives in its controller, nothing of its own to place
    internal void PlaceForQueries()
    {
        if (IsDestroyed || !_queryCounted || !Enabled.Value || Type.Value == ColliderType.CharacterOnly)
            return;
        (Hook as IColliderPlacementHook)?.PlaceForQueries();
    }

    // applies requested only by slot motion. a collider on an avatar bone requests every frame just to follow
    // if every request since the last apply was one of these, the hook only places the body -xlinka
    public int MoveRequests { get; private set; }

    private void Follow()
    {
        MoveRequests++;
        RunApplyChanges();
    }

    // avatar this collider sits on, looked up again every 60 frames. _passRoot is set while the avatar pass handles it
    private Slot? _passRoot;
    private ulong _rootAt = ulong.MaxValue;
    private Slot? _root;
    private float4x4 _passPose;
    private bool _passPoseValid;

    private Slot? AvatarRoot(ulong frame)
    {
        if (_rootAt == ulong.MaxValue || frame - _rootAt > 60 || frame < _rootAt)
        {
            _root = Avatar.AvatarViewLod.RootOf(Slot);
            _rootAt = frame;
        }
        return _root;
    }

    private void OnSlotTransformChanged(Slot _)
    {
        // part of a body further down, the body re-poses the shape and this colliders hook has no body to move
        if (_body != null && !_body.IsDestroyed)
        {
            _body.MarkPartMoved();
            return;
        }
        var world = World;
        if (world != null && Slot != null && AvatarRoot(world.Time?.UpdateIndex ?? 0) is { } root)
        {
            // on an avatar, the avatar pass handles moves from here
            Slot.WorldTransformChanged -= OnSlotTransformChanged;
            _watchingMoves = false;
            _passRoot = root;
            _passPoseValid = false;
            AvatarColliderPass.For(world).Add(this, root);
            SyncQueryCount();
        }
        Follow();
    }

    // called by the avatar pass when due, follows if the world matrix moved since the last follow
    // false when the collider left the avatar and went back on its slots event, the pass drops it
    internal bool PassLook(ulong frame)
    {
        if (IsDestroyed || Slot == null || _passRoot == null)
        {
            _passRoot = null;
            SyncQueryCount();
            return false;
        }
        if (!ReferenceEquals(AvatarRoot(frame), _passRoot))
        {
            _passRoot = null;
            WatchMoves();
            Follow();
            return false;
        }
        var pose = Slot.LocalToWorld;
        if (_passPoseValid && pose == _passPose)
            return true;
        _passPose = pose;
        _passPoseValid = true;
        if (_body != null && !_body.IsDestroyed)
            _body.MarkPartMoved();
        else
            Follow();
        return true;
    }

    private void LeavePass()
    {
        if (_passRoot == null)
            return;
        if (World is { } world)
            AvatarColliderPass.For(world).Remove(this, _passRoot);
        _passRoot = null;
    }

    // ABSTRACT METHODS

    // centred on Offset. not the collision shape, the hook builds that, only culling, fitting and overlap pre-tests
    public abstract BoundingBox GetLocalBounds();

    private void OnSlotActiveChanged(Slot _) => RunApplyChanges();

    // CLEANUP

    public override void OnDestroy()
    {
        World?.UnregisterCollider(this);

        if (Slot != null)
        {
            if (_watchingMoves)
                Slot.WorldTransformChanged -= OnSlotTransformChanged;
            _watchingMoves = false;
            Slot.ActiveChanged -= OnSlotActiveChanged;
        }
        LeavePass();
        // off the slot's count whatever the flags say by now
        if (_queryCounted && Slot != null)
        {
            _queryCounted = false;
            Slot.QueryColliders--;
        }

        _owner?.OnColliderRemoved(this);
        _owner = null!;
        _body?.MarkCollidersDirty();
        _body = null;

        base.OnDestroy();
        LumoraLogger.Debug($"Collider: Destroyed {GetType().Name}");
    }
}

