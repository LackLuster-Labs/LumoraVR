// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using LumoraRigidBody = Lumora.Core.Components.RigidBody;

namespace Lumora.Godot.Hooks;

// of course godot only reports contacts for free rigid bodies, so held and kinematic objects and walking
// capsules get queried once a frame from slots with listeners
// the machine moving an object reports its contacts with surfaces and movers, static surfaces report locally
// moved objects entering them and a users machine reports capsule contacts to both sides - xlinka
public partial class WorldHook : IPhysicsShapeQueryHook
{
    // a capsule walks a hair off what it stands on and against, so it reaches this much further
    private const float PersonReach = 0.02f;
    private const float PieceMargin = 0.005f;
    private const int MaxPieceHits = 64;

    private enum HitKind { Static, Moving, Rigid, Person }

    private readonly struct Piece
    {
        public readonly Rid Shape;
        public readonly Transform3D At;

        public Piece(Rid shape, Transform3D at)
        {
            Shape = shape;
            At = at;
        }
    }

    private readonly struct Hit
    {
        public readonly Rid Body;
        public readonly Lumora.Core.Slot Slot;
        public readonly HitKind Kind;

        public Hit(Rid body, Lumora.Core.Slot slot, HitKind kind)
        {
            Body = body;
            Slot = slot;
            Kind = kind;
        }
    }

    private readonly List<Piece> _pieces = new();
    private readonly List<Rid> _pieceOwners = new();
    private readonly List<Hit> _pieceHits = new();
    private PhysicsShapeQueryParameters3D? _pieceQuery;
    private global::Godot.Collections.Array<Rid>? _pieceExclude;
    // shared like the query, every reader is done with it before the next piece query runs -xlinka
    private PhysicsIntersectShapeResult3D? _pieceFound;
    private PhysicsGetRestInfoResult3D? _pieceContact;
    private CapsuleShape3D? _reachShape;

    // QUERIES IN A COLLIDER'S OWN SHAPE

    public int OverlapMoving(Collider collider, List<Lumora.Core.Slot> results)
    {
        results.Clear();
        var space = GetSpace();
        if (space == null || !PiecesOf(collider, _pieces, _pieceOwners))
            return 0;
        foreach (var piece in _pieces)
        {
            bool hollow = IsHollow(piece.Shape);
            if (hollow)
                HitsOf(space, Box(BoundsSpan(collider)).GetRid(), BoundsAt(collider), PieceMargin, CollisionBit, _pieceOwners, _pieceHits);
            else
                HitsOf(space, piece.Shape, piece.At, PieceMargin, CollisionBit, _pieceOwners, _pieceHits);
            foreach (var hit in _pieceHits)
            {
                if (hit.Kind is HitKind.Moving or HitKind.Rigid && !results.Contains(hit.Slot)
                    && (!hollow || TouchesFromInside(space, hit.Body, _pieceOwners)))
                    results.Add(hit.Slot);
            }
        }
        return results.Count;
    }

    // a mesh cant be queried with, only hit, bloody useless, so whatevers in its bounds gets queried in its own shape
    // against the mesh -xlinka
    private static bool IsHollow(Rid shape)
        => PhysicsServer3D.ShapeGetType(shape) is PhysicsServer3D.ShapeType.ConcavePolygon or PhysicsServer3D.ShapeType.Heightmap;

    private static float3 BoundsSpan(Collider collider)
    {
        var bounds = collider.GetLocalBounds();
        var span = bounds.Max - bounds.Min;
        var scale = collider.Slot.GlobalScale;
        return new float3(System.MathF.Max(System.MathF.Abs(span.x * scale.x), 1e-3f), System.MathF.Max(System.MathF.Abs(span.y * scale.y), 1e-3f),
            System.MathF.Max(System.MathF.Abs(span.z * scale.z), 1e-3f));
    }

    private static Transform3D BoundsAt(Collider collider)
    {
        var bounds = collider.GetLocalBounds();
        var middle = collider.Slot.LocalPointToGlobal((bounds.Min + bounds.Max) * 0.5f);
        return new Transform3D(ToBasis(collider.Slot.GlobalRotation), new Vector3(middle.x, middle.y, middle.z));
    }

    private readonly List<Piece> _candidatePieces = new();
    private readonly List<Rid> _candidateOwners = new();

    private bool TouchesFromInside(PhysicsDirectSpaceState3D space, Rid body, List<Rid> target)
    {
        AddBodyPieces(body, _candidatePieces, _candidateOwners);
        try
        {
            var query = _pieceQuery!;
            var exclude = _pieceExclude!;
            foreach (var piece in _candidatePieces)
            {
                query.ShapeRid = piece.Shape;
                query.Transform = piece.At;
                query.Margin = PieceMargin;
                query.CollisionMask = CollisionBit;
                query.CollideWithAreas = true;
                query.CollideWithBodies = false;
                exclude.Clear();
                query.Exclude = exclude;
                var hits = PieceFound();
                space.IntersectShapeInto(query, hits);
                int count = hits.GetIntersectionCount();
                for (int i = 0; i < count; i++)
                {
                    if (target.Contains(hits.GetColliderRid(i)))
                        return true;
                }
            }
            return false;
        }
        finally
        {
            _candidatePieces.Clear();
            _candidateOwners.Clear();
        }
    }

    public bool OverlapsCapsule(Collider collider, in float3 bottom, in float3 top, float radius)
    {
        var space = GetSpace();
        if (space == null || radius <= 0f || !PiecesOf(collider, _pieces, _pieceOwners))
            return false;
        // a person's body stands upright, bottom under top
        float length = System.MathF.Abs(top.y - bottom.y);
        var middle = (bottom + top) * 0.5f;
        var shape = Capsule(radius, length + radius * 2f);
        var query = _pieceQuery ??= new PhysicsShapeQueryParameters3D();
        query.ShapeRid = shape.GetRid();
        query.Transform = new Transform3D(Basis.Identity, new Vector3(middle.x, middle.y, middle.z));
        query.Margin = 0f;
        query.CollisionMask = CollisionBit;
        query.CollideWithAreas = true;
        query.CollideWithBodies = true;
        var exclude = _pieceExclude ??= new global::Godot.Collections.Array<Rid>();
        exclude.Clear();
        query.Exclude = exclude;
        var hits = PieceFound();
        space.IntersectShapeInto(query, hits);
        int count = hits.GetIntersectionCount();
        for (int i = 0; i < count; i++)
        {
            if (_pieceOwners.Contains(hits.GetColliderRid(i)))
                return true;
        }
        return false;
    }

    private PhysicsIntersectShapeResult3D PieceFound() => _pieceFound ??= new PhysicsIntersectShapeResult3D { MaxIntersections = MaxPieceHits };

    private bool PiecesOf(Collider collider, List<Piece> into, List<Rid> owners)
    {
        into.Clear();
        owners.Clear();
        if (collider == null || collider.IsDestroyed || collider.Slot == null)
            return false;
        if (collider.Type.Value == ColliderType.CharacterOnly)
        {
            if (collider.Slot.GetComponent<CharacterController>()?.Hook is CharacterControllerHook person
                && person.GodotCharacterBody is { } body && GodotObject.IsInstanceValid(body))
                AddBodyPieces(body.GetRid(), into, owners);
        }
        else if (collider.Body is { IsDestroyed: false } rigid && rigid.Hook is RigidBodyHook carrier && carrier.BodyRid.IsValid)
            AddRigidPieces(carrier, into, owners);
        else if (collider.Hook is PhysicsColliderHook own && own.SpaceRid.IsValid)
        {
            if (own.IsQueryArea)
                AddAreaPieces(own.SpaceRid, into, owners);
            else
                AddBodyPieces(own.SpaceRid, into, owners);
        }
        return into.Count > 0;
    }

    // a body of one shape or the characters capsule, every shape it has is on
    private static void AddBodyPieces(Rid body, List<Piece> into, List<Rid> owners)
    {
        owners.Add(body);
        var at = BodyPose(body);
        int count = PhysicsServer3D.BodyGetShapeCount(body);
        for (int i = 0; i < count; i++)
            into.Add(new Piece(PhysicsServer3D.BodyGetShape(body, i), at * PhysicsServer3D.BodyGetShapeTransform(body, i)));
    }

    private readonly List<(Rid Shape, Transform3D Pose)> _rigidShapes = new();

    private void AddRigidPieces(RigidBodyHook rigid, List<Piece> into, List<Rid> owners)
    {
        var body = rigid.BodyRid;
        owners.Add(body);
        var at = BodyPose(body);
        _rigidShapes.Clear();
        rigid.LiveShapes(_rigidShapes);
        foreach (var (shape, pose) in _rigidShapes)
            into.Add(new Piece(shape, at * pose));
    }

    // the direct state hands the pose back as a plain struct, BodyGetState boxes it in a Variant that drags a
    // finalizer along on every bloody call. a body outside any space has no direct state so it goes the old way -xlinka
    private static Transform3D BodyPose(Rid body)
        => PhysicsServer3D.BodyGetDirectState(body) is { } state
            ? state.Transform
            : PhysicsServer3D.BodyGetState(body, PhysicsServer3D.BodyState.Transform).AsTransform3D();

    private static void AddAreaPieces(Rid area, List<Piece> into, List<Rid> owners)
    {
        owners.Add(area);
        var at = PhysicsServer3D.AreaGetTransform(area);
        int count = PhysicsServer3D.AreaGetShapeCount(area);
        for (int i = 0; i < count; i++)
            into.Add(new Piece(PhysicsServer3D.AreaGetShape(area, i), at * PhysicsServer3D.AreaGetShapeTransform(area, i)));
    }

    private void HitsOf(PhysicsDirectSpaceState3D space, Rid shape, Transform3D at, float margin, uint mask, List<Rid> own, List<Hit> into)
    {
        into.Clear();
        var query = _pieceQuery ??= new PhysicsShapeQueryParameters3D();
        query.ShapeRid = shape;
        query.Transform = at;
        query.Margin = margin;
        query.CollisionMask = mask;
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;
        var exclude = _pieceExclude ??= new global::Godot.Collections.Array<Rid>();
        exclude.Clear();
        foreach (var rid in own)
            exclude.Add(rid);
        query.Exclude = exclude;
        var hits = PieceFound();
        space.IntersectShapeInto(query, hits);
        int count = hits.GetIntersectionCount();
        for (int i = 0; i < count; i++)
        {
            var rid = hits.GetColliderRid(i);
            var node = hits.GetCollider(i);
            HitKind kind;
            Lumora.Core.Slot? slot;
            if (_standInBodies.Contains(rid))
            {
                kind = HitKind.Person;
                slot = StandInRoot(rid);
            }
            else
            {
                kind = node is CharacterBody3D ? HitKind.Person : PhysicsServer3D.BodyGetMode(rid) switch
                {
                    PhysicsServer3D.BodyMode.Static => HitKind.Static,
                    PhysicsServer3D.BodyMode.Kinematic => HitKind.Moving,
                    _ => HitKind.Rigid,
                };
                if (!_slotsByBody.TryGetValue(rid, out slot))
                    slot = ResolveSlot(node as Node);
            }
            if (slot != null && InThisWorld(slot) && !slot.IsDestroyed)
                into.Add(new Hit(rid, slot, kind));
        }
    }

    private Lumora.Core.Slot? StandInRoot(Rid body)
    {
        foreach (var (user, standIn) in _standIns)
        {
            if (standIn.Body == body)
                return user.Root?.Slot;
        }
        return null;
    }

    // the mover is the user holding or wearing it, else the host. a rigid body goes by its own simulation owner
    private bool MovedHere(Lumora.Core.Slot slot, Rid body)
    {
        if (slot.GetComponent<LumoraRigidBody>() is { IsDestroyed: false } rigid && rigid.Hook is RigidBodyHook hook && hook.BodyRid == body)
            return rigid.IsSimulationOwner;
        return slot.ActiveUserRoot != null ? slot.IsUnderLocalUser : Owner.IsAuthority;
    }

    // POLLING

    private readonly List<Lumora.Core.Slot> _watchedSlots = new();
    private readonly Dictionary<Lumora.Core.Slot, Dictionary<Lumora.Core.Slot, (float3 Point, float3 Normal)>> _touchesOf = new();
    private readonly Dictionary<Lumora.Core.Slot, (float3 Point, float3 Normal)> _touchesNow = new();
    private Dictionary<Lumora.Core.Slot, (float3 Point, float3 Normal)> _personTouches = new();
    private readonly List<Lumora.Core.Slot> _touchGone = new();
    private Lumora.Core.Slot? _personSlot;

    private void PollTouches()
    {
        var world = Owner;
        if (world == null || world.IsDisposed)
            return;
        var physics = world.Physics;
        if (!physics.WatchesContacts)
        {
            _touchesOf.Clear();
            return;
        }
        var space = GetSpace();
        if (space == null)
            return;
        PersonTouches(space);
        physics.CopyWatchedSlots(_watchedSlots);
        _touchGone.Clear();
        foreach (var slot in _touchesOf.Keys)
        {
            if (!_watchedSlots.Contains(slot))
                _touchGone.Add(slot);
        }
        foreach (var slot in _touchGone)
            _touchesOf.Remove(slot);

        foreach (var slot in _watchedSlots)
        {
            _touchesNow.Clear();
            if (!slot.IsDestroyed && slot.IsActive)
                TouchesFrom(space, slot, _touchesNow);
            if (!_touchesOf.TryGetValue(slot, out var before))
            {
                if (_touchesNow.Count == 0)
                    continue;
                before = new Dictionary<Lumora.Core.Slot, (float3, float3)>();
                _touchesOf[slot] = before;
            }
            _touchGone.Clear();
            foreach (var other in before.Keys)
            {
                if (!_touchesNow.ContainsKey(other))
                    _touchGone.Add(other);
            }
            foreach (var other in _touchGone)
            {
                before.Remove(other);
                physics.ReportTouch(slot, other, false, float3.Zero, float3.Zero);
            }
            foreach (var (other, contact) in _touchesNow)
            {
                if (before.ContainsKey(other))
                    continue;
                before[other] = contact;
                physics.ReportTouch(slot, other, true, contact.Point, contact.Normal);
            }
            if (before.Count == 0)
                _touchesOf.Remove(slot);
        }
    }

    private void TouchesFrom(PhysicsDirectSpaceState3D space, Lumora.Core.Slot slot, Dictionary<Lumora.Core.Slot, (float3 Point, float3 Normal)> now)
    {
        if (ReferenceEquals(slot, _personSlot))
        {
            foreach (var (other, contact) in _personTouches)
                now[other] = contact;
            return;
        }
        if (_personSlot != null && _personTouches.TryGetValue(slot, out var met))
            now[_personSlot] = (met.Point, -met.Normal);

        if (slot.GetComponent<LumoraRigidBody>() is { IsDestroyed: false } rigid)
        {
            // free here then godot reports it, simulated on another peer then that peer does
            if (rigid.Hook is not RigidBodyHook hook || !hook.BodyRid.IsValid || !rigid.IsSimulationOwner || FreeHere(rigid, out _))
                return;
            _pieces.Clear();
            _pieceOwners.Clear();
            AddRigidPieces(hook, _pieces, _pieceOwners);
            LookFrom(space, slot, mover: true, now);
            return;
        }
        foreach (var collider in slot.GetComponents<Collider>())
        {
            if (collider.IsDestroyed || !collider.Enabled || !collider.IsSolid || collider.Hook is not PhysicsColliderHook own || !own.SpaceRid.IsValid)
                continue;
            bool mover = own.IsMovingBody;
            if (mover && !MovedHere(slot, own.SpaceRid))
                continue;
            if (!mover && !own.IsStaticBody)
                continue;
            _pieces.Clear();
            _pieceOwners.Clear();
            AddBodyPieces(own.SpaceRid, _pieces, _pieceOwners);
            LookFrom(space, slot, mover, now);
        }
    }

    // a local mover checks surfaces and other movers, a surface checks the movers this machine pushes into it
    // rigid bodies report their own touches, users theirs. a user's own body and held things never count -xlinka
    private void LookFrom(PhysicsDirectSpaceState3D space, Lumora.Core.Slot self, bool mover, Dictionary<Lumora.Core.Slot, (float3 Point, float3 Normal)> now)
    {
        var holder = self.ActiveUserRoot;
        foreach (var piece in _pieces)
        {
            HitsOf(space, piece.Shape, piece.At, PieceMargin, CollisionBit, _pieceOwners, _pieceHits);
            for (int i = 0; i < _pieceHits.Count; i++)
            {
                var hit = _pieceHits[i];
                if (ReferenceEquals(hit.Slot, self) || now.ContainsKey(hit.Slot))
                    continue;
                if (holder != null && ReferenceEquals(hit.Slot.ActiveUserRoot, holder))
                    continue;
                bool takes = mover ? hit.Kind is HitKind.Static or HitKind.Moving : hit.Kind == HitKind.Moving && MovedHere(hit.Slot, hit.Body);
                if (!takes)
                    continue;
                now[hit.Slot] = Known(self, hit.Slot) ?? MeetAt(space, piece, i);
            }
        }
    }

    private (float3 Point, float3 Normal)? Known(Lumora.Core.Slot self, Lumora.Core.Slot other)
        => _touchesOf.TryGetValue(self, out var known) && known.TryGetValue(other, out var contact) ? contact : null;

    // contact point for a touch start, rest point of the piece against that one body
    private (float3 Point, float3 Normal) MeetAt(PhysicsDirectSpaceState3D space, Piece piece, int target)
    {
        var query = _pieceQuery!;
        query.ShapeRid = piece.Shape;
        query.Transform = piece.At;
        var exclude = _pieceExclude!;
        exclude.Clear();
        foreach (var rid in _pieceOwners)
            exclude.Add(rid);
        for (int i = 0; i < _pieceHits.Count; i++)
        {
            if (i != target)
                exclude.Add(_pieceHits[i].Body);
        }
        query.Exclude = exclude;
        var info = _pieceContact ??= new PhysicsGetRestInfoResult3D();
        var origin = piece.At.Origin;
        if (!space.GetRestInfoInto(query, info))
            return (new float3(origin.X, origin.Y, origin.Z), float3.Zero);
        var point = info.Point;
        var normal = info.Normal;
        return (new float3(point.X, point.Y, point.Z), new float3(normal.X, normal.Y, normal.Z));
    }

    // local user, what the slightly grown capsule overlaps among colliders that block users
    // skips their own body, held and worn things, and rigid bodies since those report their own touches
    private Dictionary<Lumora.Core.Slot, (float3 Point, float3 Normal)> _personBefore = new();

    private void PersonTouches(PhysicsDirectSpaceState3D space)
    {
        (_personBefore, _personTouches) = (_personTouches, _personBefore);
        _personTouches.Clear();
        var root = Owner.LocalUser?.Root?.Slot;
        _personSlot = null;
        if (root == null || root.IsDestroyed || !root.IsActive
            || root.GetComponent<CharacterController>()?.Hook is not CharacterControllerHook person
            || person.GodotCharacterBody is not { } body || !GodotObject.IsInstanceValid(body) || !body.IsInsideTree())
            return;
        _personSlot = root;
        var rid = body.GetRid();
        int count = PhysicsServer3D.BodyGetShapeCount(rid);
        if (count == 0)
            return;
        var at = BodyPose(rid);
        _pieceOwners.Clear();
        _pieceOwners.Add(rid);
        for (int s = 0; s < count; s++)
        {
            var shape = PhysicsServer3D.BodyGetShape(rid, s);
            var place = at * PhysicsServer3D.BodyGetShapeTransform(rid, s);
            Rid reach = shape;
            if (PhysicsServer3D.ShapeGetType(shape) == PhysicsServer3D.ShapeType.Capsule
                && PhysicsServer3D.ShapeGetData(shape).AsGodotDictionary() is { } data)
            {
                float radius = data["radius"].AsSingle() + PersonReach, height = data["height"].AsSingle() + PersonReach * 2f;
                // godot clamps capsule radius to half the height ffs, make room first then radius then height
                _reachShape ??= new CapsuleShape3D();
                _reachShape.Height = height + radius * 2f;
                _reachShape.Radius = radius;
                _reachShape.Height = height;
                reach = _reachShape.GetRid();
            }
            HitsOf(space, reach, place, PieceMargin, CharacterCollisionBit, _pieceOwners, _pieceHits);
            for (int i = 0; i < _pieceHits.Count; i++)
            {
                var hit = _pieceHits[i];
                if (hit.Kind is HitKind.Rigid or HitKind.Person || ReferenceEquals(hit.Slot.ActiveUserRoot?.Slot, root)
                    || _personTouches.ContainsKey(hit.Slot))
                    continue;
                _personTouches[hit.Slot] = _personBefore.TryGetValue(hit.Slot, out var was) ? was : MeetAt(space, new Piece(reach, place), i);
            }
        }
    }
}
