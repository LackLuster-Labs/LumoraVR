// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

public partial class WorldHook : IWorldHook, IPhysicsQueryHook, IPhysicsStepHook
{
    public World Owner { get; private set; } = null!;

    private BodyPump? _bodies;

    internal BodyPump Bodies => _bodies ??= new BodyPump(this);

    private void OnContactWatchingChanged() => _bodies?.ContactWatchingChanged();

    public Node3D WorldRoot { get; private set; } = null!;

    private readonly Dictionary<Node3D, int> _layerSnapshot = new();

    // cap on the skip-and-retry loop that keeps shared-space queries to this world
    private const int MaxQueryIterations = 16;

    // all worlds share one physics space so this bit is the only bloody thing keeping a userspace cast off a session
    // avatar
    // bit 0, godots default layer, is in no mask so an unassigned body is invisible to every world. 31 bits rotate -xlinka
    private static readonly bool[] _bitPairsHeld = new bool[15];
    private static int _nextSharedPair;
    private int _bitPair = -1;
    public uint CollisionBit { get; private set; } = 1u;

    // character blocking needs its own layer since godot only tests the character mask against the other bodys
    // layer. two bits per world, background worlds included, fifteen worlds fit and past that they share pairs in
    // rotation - xlinka
    public uint CharacterCollisionBit { get; private set; } = 2u;

    public static uint GetCharacterCollisionBitFor(World? world)
        => (world?.Hook as WorldHook)?.CharacterCollisionBit ?? 2u;

    // 1 = unassigned, no query masks it in
    public static uint GetCollisionBitFor(World? world)
        => (world?.Hook as WorldHook)?.CollisionBit ?? 1u;

    private readonly Dictionary<Lumora.Core.Slot, List<Rid>> _bodiesBySlot = new();

    // by root node, so a hit on another world's body can be named in the userspace hit log
    private static readonly Dictionary<Node, WorldHook> _hooksByRoot = new();

    // logged once per collider, what a userspace cast hit, accepted or not, its world and its layer -xlinka
    private readonly HashSet<ulong> _reportedUserspaceHits = new();

    // body -> slot, reverse of _bodiesBySlot. touches come back by body and a character body has no slot tag
    private readonly Dictionary<Rid, Lumora.Core.Slot> _slotsByBody = new();

    public void RegisterBody(Lumora.Core.Slot? slot, Rid rid)
    {
        if (slot == null || !rid.IsValid)
            return;
        _slotsByBody[rid] = slot;
        if (!_bodiesBySlot.TryGetValue(slot, out var rids))
        {
            rids = new List<Rid>(1);
            _bodiesBySlot[slot] = rids;
        }
        if (!rids.Contains(rid))
            rids.Add(rid);
    }

    public void UnregisterBody(Lumora.Core.Slot? slot, Rid rid)
    {
        if (_slotsByBody.TryGetValue(rid, out var registered) && ReferenceEquals(registered, slot))
            _slotsByBody.Remove(rid);
        if (slot == null || !_bodiesBySlot.TryGetValue(slot, out var rids))
            return;
        rids.Remove(rid);
        if (rids.Count == 0)
            _bodiesBySlot.Remove(slot);
    }

    // colliders that block walking but have no shape in the space yet, first apply pending or mesh still decoding
    // a character with nothing under it waits on these before falling -xlinka
    private readonly HashSet<object> _pendingSolids = new();

    public int PendingSolidCount => _pendingSolids.Count;

    // ColliderBodyBudget count for this world, frame, bodies made in it, their cost. held for ground = local user
    // waiting on the floor to load
    internal ulong BodyFrame = ulong.MaxValue;
    internal int BodiesMade;
    internal long BodyTicks;
    internal long StartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
    internal bool GroundHeld;

    public void NoteSolidPending(object collider, bool pending)
    {
        if (pending)
            _pendingSolids.Add(collider);
        else
            _pendingSolids.Remove(collider);
    }

    // a pending solid that could end up round this probe, see PhysicsColliderHook.MightReach -xlinka
    internal bool PendingSolidNear(Vector3 from, Vector3 to, float reach)
    {
        foreach (var pending in _pendingSolids)
        {
            if (pending is PhysicsColliderHook collider && collider.MightReach(from, to, reach))
                return true;
        }
        return false;
    }

    private readonly HashSet<Rid> _queryAreas = new();
    private readonly HashSet<Rid> _rayIgnored = new();

    public void SetQueryRules(Rid rid, bool queryArea, bool ignoreRays)
    {
        if (!rid.IsValid)
            return;
        if (queryArea)
            _queryAreas.Add(rid);
        else
            _queryAreas.Remove(rid);
        if (ignoreRays)
            _rayIgnored.Add(rid);
        else
            _rayIgnored.Remove(rid);
    }

    public void ClearQueryRules(Rid rid)
    {
        _queryAreas.Remove(rid);
        _rayIgnored.Remove(rid);
    }

    private bool CastAreas(bool hitTriggers) => hitTriggers || _queryAreas.Count > 0;

    private bool PassThrough(Rid rid, bool isArea, bool hitTriggers, bool ray)
        => (ray && _rayIgnored.Contains(rid)) || (isArea && !hitTriggers && !_queryAreas.Contains(rid));

    private void AddRegisteredExcludes(IReadOnlyList<Lumora.Core.Slot>? exclude, global::Godot.Collections.Array<Rid> excludeRids)
    {
        if (exclude == null || _bodiesBySlot.Count == 0)
            return;
        for (int i = 0; i < exclude.Count; i++)
        {
            var slot = exclude[i];
            if (slot == null || !_bodiesBySlot.TryGetValue(slot, out var rids))
                continue;
            for (int r = 0; r < rids.Count; r++)
                excludeRids.Add(rids[r]);
        }
    }

    public static WorldHook Constructor()
    {
        return new WorldHook();
    }

    public void Initialize(World owner)
    {
        Owner = owner;
        // bit pairs 1 and 2, then 3 and 4, up to 30
        int worldIndex = TakeBitPair();
        CollisionBit = 1u << (1 + worldIndex * 2);
        CharacterCollisionBit = 1u << (2 + worldIndex * 2);

        var worldManagerHook = Owner.WorldManager.Hook as WorldManagerHook;
        WorldRoot = new Node3D();
        WorldRoot.Name = $"World_{Owner.WorldName.Value}";
        WorldRoot.Visible = false;

        if (worldManagerHook?.Root != null)
        {
            worldManagerHook.Root.AddChild(WorldRoot);
        }
        else
        {
            Lumora.Core.Logging.Logger.Warn($"WorldHook.Initialize: WARNING - Could not parent WorldRoot (WorldManagerHook or Root is null)");
        }

        WorldRoot.Position = Vector3.Zero;
        WorldRoot.Rotation = Vector3.Zero;
        WorldRoot.Scale = Vector3.One;
        lock (_hooksByRoot)
        {
            _hooksByRoot[WorldRoot] = this;
        }

        Owner.GodotSceneRoot = WorldRoot;
        Owner.Physics.ContactWatchingChanged += OnContactWatchingChanged;
        Helpers.ViewerLens.Watch();

        if (Owner.IsAuthority || Owner.State == World.WorldState.Running)
        {
            ReparentExistingSlots(Owner.RootSlot);
        }

        // important for worlds that set focus before this hook was created
        ChangeFocus(Owner.Focus);
    }

    // for slots whose Node3D was made parentless before WorldRoot existed
    private void ReparentExistingSlots(Lumora.Core.Slot slot)
    {
        if (slot == null) return;

        if (slot.Hook is SlotHook slotHook && slotHook.GeneratedNode3D != null)
        {
            Node3D node3D = slotHook.GeneratedNode3D;
            // pending-parent slots are not roots
            bool isRootSlot = slot.IsRootSlot;
            bool isExplicitOrphan = slot.Parent == null && !slot.HasPendingParent && !slot.IsParentUnknown;
            if (isRootSlot || isExplicitOrphan)
            {
                if (node3D.GetParent() == null)
                {
                    WorldRoot.AddChild(node3D);
                    Lumora.Core.Logging.Logger.Debug($"WorldHook: Added orphaned root slot '{slot.SlotName.Value}' to WorldRoot");
                }
                else
                {
                    node3D.Reparent(WorldRoot, false);
                    Lumora.Core.Logging.Logger.Debug($"WorldHook: Reparented root slot '{slot.SlotName.Value}' to WorldRoot");
                }
            }
            else
            {
                if (slot.Parent?.Hook is SlotHook parentHook)
                {
                    Node3D parentNode3D = parentHook.GeneratedNode3D;
                    if (parentNode3D == null)
                    {
                        parentNode3D = parentHook.RequestNode3D();
                    }

                        if (node3D.GetParent() == null)
                    {
                        parentNode3D.AddChild(node3D);
                        Lumora.Core.Logging.Logger.Debug($"WorldHook: Added orphaned slot '{slot.SlotName.Value}' to parent '{slot.Parent.SlotName.Value}'");
                    }
                    else
                    {
                        node3D.Reparent(parentNode3D, false);
                        Lumora.Core.Logging.Logger.Debug($"WorldHook: Reparented slot '{slot.SlotName.Value}' to parent '{slot.Parent.SlotName.Value}'");
                    }
                }
            }
        }

        foreach (var child in slot.Children)
        {
            ReparentExistingSlots(child);
        }
    }

    public void ChangeFocus(World.WorldFocus focus)
    {
        switch (focus)
        {
            case World.WorldFocus.Focused:
            case World.WorldFocus.Overlay:
                WorldRoot.Visible = true;
                WorldRoot.ProcessMode = Node.ProcessModeEnum.Inherit;
                RenderHelper.RestoreHierarchyLayer(WorldRoot, _layerSnapshot);
                _layerSnapshot.Clear();
                break;

            case World.WorldFocus.PrivateOverlay:
                WorldRoot.Visible = true;
                WorldRoot.ProcessMode = Node.ProcessModeEnum.Inherit;
                RenderHelper.MakePrivate(WorldRoot, Owner, _layerSnapshot);
                break;

            case World.WorldFocus.Background:
                WorldRoot.Visible = false;
                WorldRoot.ProcessMode = Node.ProcessModeEnum.Disabled;
                break;
        }
    }

    // IPhysicsQueryHook, queries go to the godot/jolt space

    public bool Raycast(in float3 origin, in float3 direction, float maxDistance, bool hitTriggers, IReadOnlyList<Lumora.Core.Slot>? exclude, out PhysicsRaycastHit hit)
    {
        hit = default;
        var space = GetSpace();
        if (space == null)
            return false;

        var from = new Vector3(origin.x, origin.y, origin.z);
        var dir = new Vector3(direction.x, direction.y, direction.z).Normalized();
        if (dir == Vector3.Zero)
            return false;

        var query = _rayQuery ??= new PhysicsRayQueryParameters3D();
        query.From = from;
        query.To = from + dir * maxDistance;
        query.CollideWithBodies = true;
        query.CollideWithAreas = CastAreas(hitTriggers);
        // this world's bit only, other worlds' bodies never reach the retry loop
        query.CollisionMask = CollisionBit;
        var excludeRids = _rayExclude ??= new global::Godot.Collections.Array<Rid>();
        excludeRids.Clear();
        AddRegisteredExcludes(exclude, excludeRids);
        query.Exclude = excludeRids;

        bool report = IsUserspaceWorld;

        // the loop skips untagged bodies of this world which are other users character capsules, unregistered bodies
        // under an excluded slot, and bodies with no resolvable slot
        // skip and cast again behind it, capped at MaxQueryIterations
        var result = _rayHit ??= new PhysicsIntersectRayResult3D();
        for (int i = 0; i < MaxQueryIterations; i++)
        {
            if (!space.IntersectRayInto(query, result))
                return false;

            var collider = result.Collider as Node;
            var rid = result.ColliderRid;
            if (PassThrough(rid, collider is Area3D, hitTriggers, ray: true))
            {
                excludeRids.Add(rid);
                query.Exclude = excludeRids;
                continue;
            }
            var slot = ResolveSlot(collider);
            bool accepted = InThisWorld(slot) && !IsExcluded(slot, exclude);
            if (report)
                ReportUserspaceHit(collider, slot, accepted);
            if (accepted)
            {
                FillHit(ref hit, result.Position, result.Normal, from, slot);
                return true;
            }
            excludeRids.Add(rid);
            // the query keeps a COPY of the exclude array not the array, ffs. reassign it every retry or the ray
            // keeps hitting the same skipped capsule and never gets past it
            query.Exclude = excludeRids;
        }
        return false;
    }

    private PhysicsRayQueryParameters3D? _rayQuery;
    private global::Godot.Collections.Array<Rid>? _rayExclude;
    // queries write into result objects kept on the hook, the dictionary and array versions made a heap of wrappers
    // per call and a beam alone casts every frame -xlinka
    private PhysicsIntersectRayResult3D? _rayHit;

    private bool IsUserspaceWorld => Owner != null && ReferenceEquals(Owner.WorldManager?.UserspaceWorld, Owner);

    private void ReportUserspaceHit(Node? collider, Lumora.Core.Slot? slot, bool accepted)
    {
        if (collider == null || !GodotObject.IsInstanceValid(collider))
            return;
        if (!_reportedUserspaceHits.Add(collider.GetInstanceId()))
            return;

        uint layer = (collider as CollisionObject3D)?.CollisionLayer ?? 0u;
        string worldName;
        string slotName;
        if (slot != null)
        {
            worldName = Owner?.WorldName.Value ?? "?";
            slotName = slot.SlotName.Value ?? "?";
        }
        else
        {
            var owningHook = FindOwningHook(collider);
            worldName = owningHook?.Owner?.WorldName.Value ?? "(no world root above the body)";
            var foreignSlot = owningHook?.ResolveSlotInOwnWorld(collider);
            slotName = foreignSlot?.SlotName.Value ?? $"(untagged {collider.Name})";
        }
        Lumora.Core.Logging.Logger.Debug(
            $"WorldHook: userspace cast {(accepted ? "accepted" : "filtered")} '{slotName}' world='{worldName}' layer=0x{layer:X}");
    }

    private static WorldHook? FindOwningHook(Node collider)
    {
        lock (_hooksByRoot)
        {
            for (var node = collider; node != null && GodotObject.IsInstanceValid(node); node = node.GetParent())
            {
                if (_hooksByRoot.TryGetValue(node, out var hook))
                    return hook;
            }
        }
        return null;
    }

    // slot or any ancestor excluded, so passing an avatar root skips the whole avatar. walks ancestors, fine for the
    // small lists callers pass
    private static bool IsExcluded(Lumora.Core.Slot? slot, IReadOnlyList<Lumora.Core.Slot>? exclude)
    {
        if (slot == null || exclude == null || exclude.Count == 0)
            return false;
        for (var s = slot; s != null; s = s.Parent)
        {
            for (int i = 0; i < exclude.Count; i++)
                if (ReferenceEquals(s, exclude[i]))
                    return true;
        }
        return false;
    }

    public bool SphereCast(in float3 origin, in float3 direction, float radius, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit)
        => ShapeCast(Sphere(radius), Basis.Identity, in origin, in direction, maxDistance, hitTriggers, out hit);

    public bool BoxCast(in float3 origin, in float3 size, in floatQ orientation, in float3 direction, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit)
        => ShapeCast(Box(size), ToBasis(orientation), in origin, in direction, maxDistance, hitTriggers, out hit);

    public bool CapsuleCast(in float3 origin, float radius, float height, in floatQ orientation, in float3 direction, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit)
        => ShapeCast(Capsule(radius, height), ToBasis(orientation), in origin, in direction, maxDistance, hitTriggers, out hit);

    public int OverlapSphere(in float3 origin, float radius, bool hitTriggers, List<Lumora.Core.Slot> results)
        => ShapeOverlap(Sphere(radius), new Transform3D(Basis.Identity, new Vector3(origin.x, origin.y, origin.z)), hitTriggers, results);

    public int OverlapBox(in float3 origin, in float3 size, in floatQ orientation, bool hitTriggers, List<Lumora.Core.Slot> results)
        => ShapeOverlap(Box(size), new Transform3D(ToBasis(orientation), new Vector3(origin.x, origin.y, origin.z)), hitTriggers, results);

    // one shape per kind and one query each for sweeps and overlaps, reset per call
    // a fresh shape, query and exclude list per call all hit the bloody finalizer and every soft body overlaps a box
    // each frame
    // safe since a shape is only read during its own query -xlinka
    private SphereShape3D? _sphereShape;
    private BoxShape3D? _boxShape;
    private CapsuleShape3D? _capsuleShape;
    private PhysicsShapeQueryParameters3D? _castQuery;
    private PhysicsShapeQueryParameters3D? _overlapQuery;
    private global::Godot.Collections.Array<Rid>? _castExclude;
    private PhysicsCastMotionResult3D? _castMotion;
    private PhysicsGetRestInfoResult3D? _castContact;
    private PhysicsIntersectShapeResult3D? _overlapHits;

    private SphereShape3D Sphere(float radius)
    {
        var shape = _sphereShape ??= new SphereShape3D();
        shape.Radius = radius;
        return shape;
    }

    private BoxShape3D Box(in float3 size)
    {
        var shape = _boxShape ??= new BoxShape3D();
        shape.Size = new Vector3(size.x, size.y, size.z);
        return shape;
    }

    // radius then height, godot clamps each against the other ffs, last set wins so a reused capsule matches a new one
    private CapsuleShape3D Capsule(float radius, float height)
    {
        var shape = _capsuleShape ??= new CapsuleShape3D();
        shape.Radius = radius;
        shape.Height = height;
        return shape;
    }

    // CastMotion gives [safe, unsafe] motion fractions, GetRestInfo at the contact recovers point/normal/collider
    private bool ShapeCast(Shape3D shape, Basis basis, in float3 origin, in float3 direction, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit)
    {
        hit = default;
        var space = GetSpace();
        if (space == null)
            return false;

        var from = new Vector3(origin.x, origin.y, origin.z);
        var dir = new Vector3(direction.x, direction.y, direction.z).Normalized();
        if (dir == Vector3.Zero)
            return false;

        var query = _castQuery ??= new PhysicsShapeQueryParameters3D();
        query.Shape = shape;
        query.CollideWithBodies = true;
        query.CollideWithAreas = CastAreas(hitTriggers);
        query.CollisionMask = CollisionBit;
        var exclude = _castExclude ??= new global::Godot.Collections.Array<Rid>();
        exclude.Clear();
        query.Exclude = exclude;
        var motion = _castMotion ??= new PhysicsCastMotionResult3D();
        var info = _castContact ??= new PhysicsGetRestInfoResult3D();

        for (int i = 0; i < MaxQueryIterations; i++)
        {
            query.Transform = new Transform3D(basis, from);
            query.Motion = dir * maxDistance;
            // the bool only says safe < 1, the cut was always on the unsafe fraction so go by that. a failed cast
            // leaves both at 1 -xlinka
            space.CastMotionInto(query, motion);
            float travel = motion.UnsafeFraction;
            if (travel >= 1f)
                return false;

            float distance = travel * maxDistance;
            var contact = from + dir * distance;
            query.Transform = new Transform3D(basis, contact);
            query.Motion = Vector3.Zero;

            if (!space.GetRestInfoInto(query, info))
                return false; // contact but no rest info to identify/scope the collider

            ulong id = info.ColliderId;
            var node = id == 0 ? null : GodotObject.InstanceFromId(id) as Node;
            var rid = info.ColliderRid;
            var slot = PassThrough(rid, node is Area3D, hitTriggers, ray: true) ? null : ResolveSlot(node);
            if (InThisWorld(slot))
            {
                FillHit(ref hit, info.Point, info.Normal, from, slot);
                hit.Distance = distance; // sweep travel to contact, not point distance
                return true;
            }
            exclude.Add(rid);
            query.Exclude = exclude;
        }
        return false;
    }

    private int ShapeOverlap(Shape3D shape, Transform3D transform, bool hitTriggers, List<Lumora.Core.Slot> results)
    {
        var space = GetSpace();
        if (space == null)
            return 0;

        var query = _overlapQuery ??= new PhysicsShapeQueryParameters3D();
        query.Shape = shape;
        query.Transform = transform;
        query.CollideWithBodies = true;
        query.CollideWithAreas = CastAreas(hitTriggers);
        query.CollisionMask = CollisionBit;

        var hits = _overlapHits ??= new PhysicsIntersectShapeResult3D { MaxIntersections = 32 };
        space.IntersectShapeInto(query, hits);
        int count = hits.GetIntersectionCount();
        for (int i = 0; i < count; i++)
        {
            ulong id = hits.GetColliderId(i);
            var node = id == 0 ? null : GodotObject.InstanceFromId(id) as Node;
            if (PassThrough(hits.GetColliderRid(i), node is Area3D, hitTriggers, ray: false))
                continue;
            var slot = ResolveSlot(node);
            if (InThisWorld(slot) && !results.Contains(slot!))
                results.Add(slot!);
        }
        return results.Count;
    }

    // reused across hundreds of per-particle soft-body resolves a frame, a shape + query params per particle churns
    // the GC like shit -xlinka
    private SphereShape3D? _resolveShape;
    private float _resolveRadius = float.NaN;
    private PhysicsShapeQueryParameters3D? _resolveQuery;
    private global::Godot.Collections.Array<Rid>? _resolveExclude;
    private PhysicsGetRestInfoResult3D? _resolveContact;

    private PhysicsShapeQueryParameters3D PrepareSphereQuery(float radius, IReadOnlyList<Lumora.Core.Slot>? exclude)
    {
        if (_resolveShape == null)
        {
            _resolveShape = new SphereShape3D();
            _resolveRadius = float.NaN;
        }
        // Godot emits Changed and updates physics even when this radius hasnt changed. - xlinka
        if (_resolveRadius != radius)
        {
            _resolveShape.Radius = radius;
            _resolveRadius = radius;
        }
        var query = _resolveQuery ??= new PhysicsShapeQueryParameters3D
        {
            Shape = _resolveShape,
            CollideWithBodies = true,
            CollideWithAreas = false,
            CollisionMask = CollisionBit,
        };
        _resolveExclude ??= new global::Godot.Collections.Array<Rid>();
        _resolveExclude.Clear();
        AddRegisteredExcludes(exclude, _resolveExclude);
        query.Exclude = _resolveExclude;
        return query;
    }

    public bool ResolveSphere(in float3 center, float radius, IReadOnlyList<Lumora.Core.Slot>? exclude, out float3 correctedCenter, out float3 normal)
    {
        correctedCenter = center;
        normal = float3.Up;
        var space = GetSpace();
        if (space == null || radius <= 0f)
            return false;

        var query = PrepareSphereQuery(radius, exclude);

        var basis = Basis.Identity;
        var c = new Vector3(center.x, center.y, center.z);
        var info = _resolveContact ??= new PhysicsGetRestInfoResult3D();
        // GetRestInfo only gives the deepest contact. foreign-world or excluded collider means skip and retry so an
        // in-world contact under it still resolves
        for (int i = 0; i < MaxQueryIterations; i++)
        {
            query.Transform = new Transform3D(basis, c);
            if (!space.GetRestInfoInto(query, info))
                return false;

            var slot = ResolveSlotById(info.ColliderId);
            if (InThisWorld(slot) && !IsExcluded(slot, exclude))
            {
                var point = info.Point;
                var n = info.Normal;
                correctedCenter = new float3(point.X + n.X * radius, point.Y + n.Y * radius, point.Z + n.Z * radius);
                normal = new float3(n.X, n.Y, n.Z);
                return true;
            }
            _resolveExclude!.Add(info.ColliderRid);
            query.Exclude = _resolveExclude;
        }
        return false;
    }

    // cached once a frame, World3D and its space state are each a binding lookup per cast, half what a bloody ray costs -xlinka
    private PhysicsDirectSpaceState3D? _space;
    private ulong _spaceFrame = ulong.MaxValue;

    private PhysicsDirectSpaceState3D? GetSpace()
    {
        ulong frame = global::Godot.Engine.GetProcessFrames();
        if (frame == _spaceFrame && (_space == null || GodotObject.IsInstanceValid(_space)))
            return _space;
        _spaceFrame = frame;
        _space = WorldRoot == null || !GodotObject.IsInstanceValid(WorldRoot) || !WorldRoot.IsInsideTree()
            ? null
            : WorldRoot.GetWorld3D()?.DirectSpaceState;
        return _space;
    }

    private void FillHit(ref PhysicsRaycastHit hit, Vector3 point, Vector3 normal, Vector3 from, Lumora.Core.Slot? slot)
    {
        hit.Point = new float3(point.X, point.Y, point.Z);
        hit.Normal = new float3(normal.X, normal.Y, normal.Z);
        hit.Distance = from.DistanceTo(point);
        hit.Slot = slot;
    }

    // one godot physics space for all worlds so keep only this worlds hits. unresolved collider, no slot or foreign
    // node, isnt ours
    private bool InThisWorld(Lumora.Core.Slot? slot) => slot != null && ReferenceEquals(slot.World, Owner);

    private static Basis ToBasis(in floatQ orientation)
        => new Basis(new Quaternion(orientation.x, orientation.y, orientation.z, orientation.w));

    // GetRestInfo gives "collider_id", an ObjectID, not the "collider" node IntersectRay/IntersectShape give, cheers
    // godot
    // resolve the node from the id then the slot as usual -xlinka
    private Lumora.Core.Slot? ResolveSlotById(ulong instanceId)
    {
        if (instanceId == 0)
            return null;
        return ResolveSlot(GodotObject.InstanceFromId(instanceId) as Node);
    }

    // only bodies under this worlds root resolve, RefIDs are per world so a foreign id lands on some unrelated slot
    // registration first then the LumoraSlotRef meta on the node
    public Lumora.Core.Slot? SlotOfBody(Node? node)
    {
        if (node is CollisionObject3D body && GodotObject.IsInstanceValid(body) && _slotsByBody.TryGetValue(body.GetRid(), out var slot))
            return slot;
        return ResolveSlot(node);
    }

    private Lumora.Core.Slot? ResolveSlot(Node? collider)
    {
        if (collider == null || WorldRoot == null || !GodotObject.IsInstanceValid(WorldRoot) || !WorldRoot.IsAncestorOf(collider))
            return null;
        return ResolveSlotInOwnWorld(collider);
    }

    private Lumora.Core.Slot? ResolveSlotInOwnWorld(Node? collider)
    {
        var node = collider;
        while (node != null && GodotObject.IsInstanceValid(node))
        {
            if (SlotRefMeta.TryRead(node, out var id))
            {
                return Owner?.ReferenceController?.GetObjectOrNull(id) as Lumora.Core.Slot;
            }
            node = node.GetParent();
        }
        return null;
    }

    private int TakeBitPair()
    {
        lock (_bitPairsHeld)
        {
            for (int i = 0; i < _bitPairsHeld.Length; i++)
            {
                if (_bitPairsHeld[i])
                    continue;
                _bitPairsHeld[i] = true;
                _bitPair = i;
                return i;
            }
            Lumora.Core.Logging.Logger.Warn("WorldHook: more than 15 worlds open, so two share collision bits");
            _nextSharedPair = (_nextSharedPair + 1) % _bitPairsHeld.Length;
            return _nextSharedPair;
        }
    }

    public void Destroy()
    {
        if (Owner != null)
            Owner.Physics.ContactWatchingChanged -= OnContactWatchingChanged;
        _bodies?.Dispose();
        _bodies = null;
        FreeStandIns();
        if (_bitPair >= 0)
        {
            lock (_bitPairsHeld)
                _bitPairsHeld[_bitPair] = false;
            _bitPair = -1;
        }
        if (WorldRoot != null)
        {
            lock (_hooksByRoot)
            {
                _hooksByRoot.Remove(WorldRoot);
            }
        }
        _bodiesBySlot.Clear();
        _reportedUserspaceHits.Clear();
        _rayQuery?.Dispose(); _rayQuery = null;
        _castQuery?.Dispose(); _castQuery = null;
        _overlapQuery?.Dispose(); _overlapQuery = null;
        _resolveQuery?.Dispose(); _resolveQuery = null;
        _rayHit?.Dispose(); _rayHit = null;
        _castMotion?.Dispose(); _castMotion = null;
        _castContact?.Dispose(); _castContact = null;
        _overlapHits?.Dispose(); _overlapHits = null;
        _resolveContact?.Dispose(); _resolveContact = null;
        _touchHits?.Dispose(); _touchHits = null;
        _pieceFound?.Dispose(); _pieceFound = null;
        _pieceContact?.Dispose(); _pieceContact = null;
        if (_rayExclude != null) ((global::Godot.Collections.Array)_rayExclude).Dispose();
        if (_castExclude != null) ((global::Godot.Collections.Array)_castExclude).Dispose();
        if (_resolveExclude != null) ((global::Godot.Collections.Array)_resolveExclude).Dispose();
        _rayExclude = _castExclude = _resolveExclude = null;
        _sphereShape?.Dispose(); _sphereShape = null;
        _boxShape?.Dispose(); _boxShape = null;
        _capsuleShape?.Dispose(); _capsuleShape = null;
        _resolveShape?.Dispose(); _resolveShape = null;
        _resolveRadius = float.NaN;
        _space = null;
        _spaceFrame = ulong.MaxValue;
        if (WorldRoot != null && GodotObject.IsInstanceValid(WorldRoot))
        {
            WorldRoot.QueueFree();
        }

        WorldRoot = null!;
        Owner = null!;
    }
}
