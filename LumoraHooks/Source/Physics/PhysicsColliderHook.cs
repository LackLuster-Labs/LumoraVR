// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Core.Physics;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks
{
    [ImplementableHook(typeof(BoxCollider), typeof(CapsuleCollider), typeof(SphereCollider), typeof(CylinderCollider), typeof(Lumora.Core.Components.MeshCollider), typeof(ConeCollider), typeof(TriangleCollider), typeof(ConvexHullCollider))]
    public class PhysicsColliderHook : ComponentHook<Collider>, IColliderPlacementHook
    {
        private Node3D _bodyNode = null!;
        private CollisionShape3D _collisionShape = null!;
        private Shape3D _shape = null!;
        private BodyKind _kind;
        private MeshInstance3D _debugMesh = null!;
        private static bool _showDebugColliders = false;

        private readonly Lumora.Godot.Helpers.ColliderShapeBake _bake = new();

        // Static stays put, Moving is kinematic and carries and wakes what rests on it and pushes what it moves into
        // Query is an Area3D nothing collides with, only casts find it
        private enum BodyKind { None, Static, Moving, Query }

        // last values pushed to the physics server, so a per-frame re-apply on a moving collider skips rewriting the same numbers
        private bool _lastEnabled;
        private uint _lastLayer = uint.MaxValue;
        private uint _lastMask = uint.MaxValue;
        private Vector3 _lastBodyPosition = new Vector3(float.NaN, float.NaN, float.NaN);
        private Quaternion _lastBodyRotation = new Quaternion(float.NaN, float.NaN, float.NaN, float.NaN);
        private int _lastQueryRules = -1;

        // body is parented under the world root and placed from the slot
        protected override bool ReadsNodePose => false;

        public override void Initialize()
        {
            base.Initialize();
            // no body here, Type.Value might not be set yet so creation waits for ApplyChanges()
            NoteSolidPending(true);
            _bake.Ready = ShapeArrived;
        }

        // worker thread, a mesh or hull shape finished building. the apply that puts it on the body runs on the world
        // thread like every other
        private void ShapeArrived()
        {
            var owner = Owner;
            var world = owner?.World;
            if (owner == null || world == null || owner.IsDestroyed)
                return;
            world.RunSynchronously(() =>
            {
                if (!owner.IsDestroyed)
                    owner.MarkChangeDirty();
            });
        }

        private void NoteSolidPending(bool pending)
            => (Owner?.World?.Hook as WorldHook)?.NoteSolidPending(this, pending);

        // still pending, could its shape land within reach of this segment. no size yet, a mesh decoding or on its
        // way from the host, could be anywhere so it counts -xlinka
        internal bool MightReach(Vector3 from, Vector3 to, float reach)
        {
            var owner = Owner;
            var slot = owner?.Slot;
            if (owner == null || owner.IsDestroyed || slot == null || slot.IsDestroyed)
                return false;
            var local = owner.GetLocalBounds();
            var extent = local.Max - local.Min;
            if (!(extent.x > 0f || extent.y > 0f || extent.z > 0f))
                return true;
            var bounds = local.Transformed(slot.LocalToWorld);
            var min = bounds.Min;
            var max = bounds.Max;
            if (!float.IsFinite(min.x) || !float.IsFinite(min.y) || !float.IsFinite(min.z)
                || !float.IsFinite(max.x) || !float.IsFinite(max.y) || !float.IsFinite(max.z))
                return true;
            var low = from.Min(to) - Vector3.One * reach;
            var high = from.Max(to) + Vector3.One * reach;
            return max.x >= low.X && min.x <= high.X && max.y >= low.Y && min.y <= high.Y && max.z >= low.Z && min.z <= high.Z;
        }

        // area rid for a trigger, else the body rid, for queries in the collider's own shape
        internal Rid SpaceRid => _registeredRid;
        internal bool IsQueryArea => _kind == BodyKind.Query;
        internal bool IsMovingBody => _kind == BodyKind.Moving;
        internal bool IsStaticBody => _kind == BodyKind.Static;

        // a character colliders shape lives in the characters own body so edits from avatar fit or the inspector go
        // to the owning controller
        // this apply runs every frame the user root moves so only pass on a real shape change
        private BoundingBox _ownerShapeBounds;
        private bool _ownerShapeKnown;

        private void NotifyOwnerOfShape()
        {
            var owner = Owner.ColliderOwner;
            if (owner == null)
                return;
            var bounds = Owner.GetLocalBounds();
            if (_ownerShapeKnown && bounds.Min == _ownerShapeBounds.Min && bounds.Max == _ownerShapeBounds.Max)
                return;
            _ownerShapeBounds = bounds;
            _ownerShapeKnown = true;
            owner.OnColliderShapeChanged(Owner);
        }

        private bool _settled;
        private int _seenApplies;
        private int _seenMoves;
        private Vector3 _shapeScale = new(float.NaN, float.NaN, float.NaN);

        private bool FollowOnly()
        {
            int applies = Owner.ApplyRequests, moves = Owner.MoveRequests;
            bool moveOnly = _settled && applies - _seenApplies == moves - _seenMoves;
            _seenApplies = applies;
            _seenMoves = moves;
            if (!moveOnly || _bodyNode == null || !GodotObject.IsInstanceValid(_bodyNode))
                return false;
            if (!SameScale(Lumora.Godot.Helpers.ColliderShapeScaling.ScaleOf(Owner), _shapeScale))
                return false;
            UpdateTransform();
            return true;
        }

        // Query poses must reach the physics space before the normal post-update transform flush. Scale changes still wait for full shape application. - xlinka
        public void PlaceForQueries()
        {
            if (!_settled || _bodyNode == null || !GodotObject.IsInstanceValid(_bodyNode))
                return;
            if (!SameScale(Lumora.Godot.Helpers.ColliderShapeScaling.ScaleOf(Owner), _shapeScale))
                return;
            if (UpdateTransform() && _bodyNode.IsInsideTree())
                _bodyNode.ForceUpdateTransform();
        }

        private static bool SameScale(Vector3 a, Vector3 b)
        {
            const float tolerance = 1e-4f;
            return Mathf.Abs(a.X - b.X) <= tolerance * Mathf.Max(1f, Mathf.Abs(b.X))
                && Mathf.Abs(a.Y - b.Y) <= tolerance * Mathf.Max(1f, Mathf.Abs(b.Y))
                && Mathf.Abs(a.Z - b.Z) <= tolerance * Mathf.Max(1f, Mathf.Abs(b.Z));
        }

        public override void ApplyChanges()
        {
            if (FollowOnly())
                return;
            _settled = false;

            // bodys own slot checked directly, first apply can come before the body has gathered
            bool carried = Owner.Body != null
                || (Owner.IsSolid && Owner.Slot.GetComponent<Lumora.Core.Components.RigidBody>() is { IsDestroyed: false });
            if (Owner.Type.Value == ColliderType.CharacterOnly)
                NotifyOwnerOfShape();
            if (Owner.Type.Value == ColliderType.CharacterOnly || carried)
            {
                // a body already made means Type changed after init, destroy it
                if (_bodyNode != null && GodotObject.IsInstanceValid(_bodyNode))
                {
                    LumoraLogger.Debug($"PhysicsColliderHook: Destroying body - carried={carried}, Type={Owner.Type.Value}");
                    DestroyBody(true);
                }
                var carrier = Owner.Body;
                if (carrier != null && ReferenceEquals(carrier, _carrier))
                    carrier.MarkPartMoved();
                _carrier = carrier;
                NoteSolidPending(false);
                return;
            }
            _carrier = null;

            var kind = DesiredKind();

            // body creation deferred from Initialize
            WorldHook? madeIn = null;
            long madeAt = 0;
            if (_bodyNode == null || !GodotObject.IsInstanceValid(_bodyNode))
            {
                madeIn = Owner.World?.Hook as WorldHook;
                if (!ColliderBodyBudget.TakeTurn(madeIn))
                {
                    Owner.MarkChangeDirty();
                    return;
                }
                LumoraLogger.Debug($"PhysicsColliderHook: Creating body for {Owner.GetType().Name} on '{Owner.Slot.SlotName.Value}'");
                madeAt = System.Diagnostics.Stopwatch.GetTimestamp();
                CreateBody(kind);
            }
            else if (kind != _kind)
            {
                DestroyBody(true);
                CreateBody(kind);
            }

            BuildShape();

            UpdateTransform();
            if (madeAt != 0)
                ColliderBodyBudget.Spent(madeIn, System.Diagnostics.Stopwatch.GetTimestamp() - madeAt);

            PushSurface();

            uint worldBit = WorldHook.GetCollisionBitFor(Owner?.World);

            // parented under the WORLD ROOT so slot disabling never reaches this body
            // check the slot too or a switched-off subtree stays bloody solid -xlinka
            bool enabled = (Owner?.Enabled ?? false) && (Owner?.Slot?.IsActive ?? false);
            uint layer = enabled ? worldBit : 0u;

            // capsule only checks the character bit. others stay on the general bit so lasers and physics objects
            // still hit
            // Character Collider alone decides grabbable or not, a box built to stand on gets stood on -xlinka
            // never on a tool, a held one pushed people about - xlinka
            if (enabled && _kind != BodyKind.Query && (Owner?.StopsCharacters ?? false))
            {
                layer |= WorldHook.GetCharacterCollisionBitFor(Owner?.World);
            }
            // query shape is on the world bit so casts find it, and masks nothing so nothing pushes against it
            uint mask = _kind == BodyKind.Query ? 0u : (enabled ? worldBit : 0u);

            if (enabled != _lastEnabled)
            {
                _bodyNode!.Visible = enabled;
                _lastEnabled = enabled;
            }
            if (_bodyNode is CollisionObject3D collisionObject)
            {
                if (layer != _lastLayer)
                {
                    collisionObject.CollisionLayer = layer;
                    _lastLayer = layer;
                }
                if (mask != _lastMask)
                {
                    collisionObject.CollisionMask = mask;
                    _lastMask = mask;
                }
                PushQueryRules();
            }

            NoteSolidPending(enabled && _kind != BodyKind.Query
                && (layer & WorldHook.GetCharacterCollisionBitFor(Owner?.World)) != 0
                && _collisionShape?.Shape == null);
            _settled = _shapeBuilt;
        }

        // Passthrough: met by every cast, collides with nothing. Trigger: trigger casts only. SkipRaycasts: none
        private void PushQueryRules()
        {
            bool queryArea = _kind == BodyKind.Query && Owner.Type.Value == ColliderType.Passthrough;
            bool ignoreRays = Owner.SkipRaycasts.Value;
            int rules = (queryArea ? 1 : 0) | (ignoreRays ? 2 : 0);
            if (rules == _lastQueryRules)
                return;
            _lastQueryRules = rules;
            (Owner?.World?.Hook as WorldHook)?.SetQueryRules(_registeredRid, queryArea, ignoreRays);
        }

        private BodyKind DesiredKind()
        {
            var type = Owner.Type.Value;
            if (type is ColliderType.Trigger or ColliderType.Passthrough)
                return BodyKind.Query;
            if (type == ColliderType.Active && Owner.Mass.Value > 0.0001f)
                return BodyKind.Moving;
            return IsPickedUpProp() ? BodyKind.Moving : BodyKind.Static;
        }

        // a grabbable or an image on the colliders own slot. as a sensor nothing could rest on it and
        // trigger-skipping casts pass through
        // so its solid and kinematic and what sits on it moves with it when picked up. users only stand on it if its
        // a Character Collider -xlinka
        private bool IsPickedUpProp()
        {
            var slot = Owner?.Slot;
            if (slot == null)
                return false;
            return slot.GetComponent<Grabbable>() != null || slot.GetComponent<ImageProvider>() != null;
        }

        private void CreateBody(BodyKind kind)
        {
            _kind = kind;
            switch (kind)
            {
                case BodyKind.Query:
                    _bodyNode = new Area3D
                    {
                        Name = "QueryCollider",
                        Monitoring = false,
                        Monitorable = true,
                    };
                    break;
                case BodyKind.Moving:
                    // kinematic, no simulated pose goes back to the object, the body follows it and pushes what it
                    // moves into. friction and bounce from PushSurface -xlinka
                    _bodyNode = new RigidBody3D
                    {
                        Name = "MovingCollider",
                        Mass = System.MathF.Max(Owner.Mass.Value, 0.001f),
                        FreezeMode = RigidBody3D.FreezeModeEnum.Kinematic,
                        Freeze = true,
                    };
                    break;
                default:
                    _bodyNode = new StaticBody3D
                    {
                        Name = "StaticCollider",
                    };
                    break;
            }

            // background worlds keep their bodies in the physics space so their scripts still hit them
            if (_bodyNode is CollisionObject3D kept)
                kept.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;

            _collisionShape = new CollisionShape3D { Name = "Shape" };
            _bodyNode.AddChild(_collisionShape);

            if (Owner?.Slot != null)
            {
                SlotRefMeta.Tag(_bodyNode, Owner.Slot.ReferenceID);
            }

            // parent under world root to avoid double transforms
            Node3D worldRoot = (Owner?.World?.GodotSceneRoot as Node3D)!;
            Node parentNode = (Node)worldRoot ?? attachedNode!;
            parentNode.AddChild(_bodyNode);

            if (_bodyNode is CollisionObject3D created)
            {
                _registeredRid = created.GetRid();
                _registeredSlot = Owner?.Slot;
                (Owner?.World?.Hook as WorldHook)?.RegisterBody(_registeredSlot, _registeredRid);
            }
        }

        // what went into the world's body registry, the same pair gets removed on destroy
        private Rid _registeredRid;
        private Lumora.Core.Slot? _registeredSlot;

        // rigid body that last carried this collider, set by the apply that found it carried
        private Lumora.Core.Components.RigidBody? _carrier;

        // SURFACE. friction and bounce last pushed to the body, NaN before the first
        // the body uses the shared material for the pair, none for the plain surface, and a change swaps it on the
        // live body which the engine takes straight away with nothing rebuilt -xlinka
        private float _friction = float.NaN;
        private float _bounce = float.NaN;

        private void PushSurface()
        {
            if (_bodyNode is not (StaticBody3D or RigidBody3D) || !GodotObject.IsInstanceValid(_bodyNode))
                return;
            float friction = Owner.SurfaceFriction;
            float bounce = Owner.SurfaceBounce;
            if (friction == _friction && bounce == _bounce)
                return;
            bool first = float.IsNaN(_friction);
            var material = Lumora.Godot.Helpers.SharedPhysicsMaterials.Take(friction, bounce);
            // a fresh body already has the plain surface
            if (!first || material != null)
            {
                if (_bodyNode is StaticBody3D still)
                    still.PhysicsMaterialOverride = material;
                else if (_bodyNode is RigidBody3D moving)
                    moving.PhysicsMaterialOverride = material;
            }
            if (!first)
                Lumora.Godot.Helpers.SharedPhysicsMaterials.Give(_friction, _bounce);
            _friction = friction;
            _bounce = bounce;
            if (!first)
                WakeResting();
        }

        private void ReleaseSurface()
        {
            if (!float.IsNaN(_friction))
                Lumora.Godot.Helpers.SharedPhysicsMaterials.Give(_friction, _bounce);
            _friction = float.NaN;
            _bounce = float.NaN;
        }

        private const int MaxWoken = 256;
        private const float WakeReach = 0.05f;
        private static BoxShape3D? _wakeBox;
        private static PhysicsShapeQueryParameters3D? _wakeQuery;
        private static PhysicsIntersectShapeResult3D? _wakeHits;

        private void WakeResting()
        {
            if (_bodyNode is not CollisionObject3D body || !body.IsInsideTree() || Owner?.Slot == null)
                return;
            var space = body.GetWorld3D()?.DirectSpaceState;
            if (space == null)
                return;
            var bounds = Owner.GetLocalBounds().Transformed(Owner.Slot.LocalToWorld);
            var size = bounds.Max - bounds.Min;
            if (!float.IsFinite(size.x) || !float.IsFinite(size.y) || !float.IsFinite(size.z) || size.x < 0f || size.y < 0f || size.z < 0f)
                return;
            var centre = bounds.Center;
            _wakeBox ??= new BoxShape3D();
            _wakeBox.Size = new Vector3(size.x + 2f * WakeReach, size.y + 2f * WakeReach, size.z + 2f * WakeReach);
            var query = _wakeQuery ??= new PhysicsShapeQueryParameters3D();
            query.ShapeRid = _wakeBox.GetRid();
            query.Transform = new Transform3D(Basis.Identity, new Vector3(centre.x, centre.y, centre.z));
            query.CollisionMask = WorldHook.GetCollisionBitFor(Owner.World);
            query.CollideWithAreas = false;
            query.CollideWithBodies = true;
            var hits = _wakeHits ??= new PhysicsIntersectShapeResult3D { MaxIntersections = MaxWoken };
            space.IntersectShapeInto(query, hits);
            int count = hits.GetIntersectionCount();
            for (int i = 0; i < count; i++)
            {
                var rid = hits.GetColliderRid(i);
                if (rid.IsValid && PhysicsServer3D.BodyGetMode(rid) == PhysicsServer3D.BodyMode.Rigid)
                    PhysicsServer3D.BodySetState(rid, PhysicsServer3D.BodyState.Sleeping, false);
            }
        }

        private const double CookBudgetMs = 4.0;
        private static readonly long CookBudgetTicks = (long)(CookBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        private static ulong _cookFrame = ulong.MaxValue;
        private static long _cookTicks;

        private static bool TakeCookTurn()
        {
            ulong frame = global::Godot.Engine.GetProcessFrames();
            if (frame != _cookFrame)
            {
                _cookFrame = frame;
                _cookTicks = 0;
            }
            return _cookTicks < CookBudgetTicks;
        }

        private bool _shapeBuilt;

        private void BuildShape()
        {
            _shapeBuilt = false;
            if (_collisionShape == null || !GodotObject.IsInstanceValid(_collisionShape))
                return;

            var scale = Lumora.Godot.Helpers.ColliderShapeScaling.ScaleOf(Owner);
            bool cook = _bake.WouldCook(Owner, scale, simulated: false, heightField: _kind == BodyKind.Static);
            if (cook && !TakeCookTurn())
            {
                Owner.MarkChangeDirty();
                return;
            }
            long cookStart = cook ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var shape = _bake.Build(Owner, scale, simulated: false, out _, heightField: _kind == BodyKind.Static);
            if (!ReferenceEquals(_shape, shape))
            {
                _shape = shape!;
                _collisionShape.Shape = shape;
            }
            if (cook)
                _cookTicks += System.Diagnostics.Stopwatch.GetTimestamp() - cookStart;
            // settled with no shape too, mesh still pending or only zero-area triangles. a move only places the body,
            // anything that could change the result requests a full apply -xlinka
            _shapeBuilt = true;
            _shapeScale = scale;
            if (shape == null)
                return;

            var offsetVector = Lumora.Godot.Helpers.ColliderShapeScaling.OffsetOf(Owner, scale);
            // a height field is one unit a sample so its spacing, centre and turn go on the node, and a mesh or hull
            // built near the object's size gets stretched the rest of the way here
            var stretch = _bake.ShapeScale;
            var frame = _bake.HeightFieldFrame is { } field
                ? new Transform3D(Basis.FromScale(stretch) * field.Basis, offsetVector + stretch * field.Origin)
                : new Transform3D(Basis.FromScale(stretch), offsetVector);
            if (_collisionShape.Transform != frame) _collisionShape.Transform = frame;

            if (ShouldShowDebugForCollider())
            {
                UpdateDebugVisualization();
            }
            else
            {
                ClearDebugVisualization();
            }
        }

        private void UpdateDebugVisualization()
        {
            if (_debugMesh != null && GodotObject.IsInstanceValid(_debugMesh))
            {
                _debugMesh.QueueFree();
                _debugMesh = null!;
            }

            if (_bodyNode == null || !GodotObject.IsInstanceValid(_bodyNode))
                return;

            bool isImageCollider = IsImageCollider();

            _debugMesh = new MeshInstance3D();
            _debugMesh.Name = "DebugCollider";

            var material = new StandardMaterial3D();
            material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            material.AlbedoColor = new Color(0.2f, 0.5f, 1.0f, 0.8f);
            material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;

            switch (Owner)
            {
                case BoxCollider box:
                    var boxSize = ((BoxShape3D)_shape).Size;
                    if (isImageCollider)
                    {
                        _debugMesh.Mesh = BuildBoxWireMesh(boxSize);
                        material.AlbedoColor = new Color(0.75f, 0.2f, 1.0f, 1.0f);
                    }
                    else
                    {
                        var boxMesh = new BoxMesh();
                        boxMesh.Size = boxSize;
                        _debugMesh.Mesh = boxMesh;
                        material.AlbedoColor = new Color(0.2f, 0.5f, 1.0f, 0.3f);
                    }
                    break;

                case CapsuleCollider capsule:
                    var capsuleMesh = new CapsuleMesh();
                    capsuleMesh.Radius = ((CapsuleShape3D)_shape).Radius;
                    capsuleMesh.Height = ((CapsuleShape3D)_shape).Height;
                    _debugMesh.Mesh = capsuleMesh;
                    material.AlbedoColor = new Color(0.2f, 1.0f, 0.5f, 0.3f);
                    break;

                case SphereCollider sphere:
                    var sphereMesh = new SphereMesh();
                    sphereMesh.Radius = ((SphereShape3D)_shape).Radius;
                    sphereMesh.Height = sphereMesh.Radius * 2f;
                    _debugMesh.Mesh = sphereMesh;
                    material.AlbedoColor = new Color(1.0f, 0.5f, 0.2f, 0.3f);
                    break;

                case CylinderCollider cylinder:
                    var cylinderMesh = new CylinderMesh();
                    cylinderMesh.TopRadius = ((CylinderShape3D)_shape).Radius;
                    cylinderMesh.BottomRadius = ((CylinderShape3D)_shape).Radius;
                    cylinderMesh.Height = ((CylinderShape3D)_shape).Height;
                    _debugMesh.Mesh = cylinderMesh;
                    material.AlbedoColor = new Color(0.8f, 0.2f, 0.8f, 0.3f);
                    break;
            }

            _debugMesh.MaterialOverride = material;

            _debugMesh.Position = _collisionShape.Position;

            _bodyNode.AddChild(_debugMesh);
        }

        private void ClearDebugVisualization()
        {
            if (_debugMesh != null && GodotObject.IsInstanceValid(_debugMesh))
            {
                _debugMesh.QueueFree();
            }
            _debugMesh = null!;
        }

        private bool ShouldShowDebugForCollider()
        {
            return _showDebugColliders;
        }

        private bool IsImageCollider()
        {
            if (Owner?.Slot == null)
                return false;

            return Owner.Slot.GetComponent<ImageProvider>() != null;
        }

        private static ArrayMesh? BuildBoxWireMesh(Vector3 size)
        {
            float hx = size.X * 0.5f;
            float hy = size.Y * 0.5f;
            float hz = size.Z * 0.5f;

            var corners = new[]
            {
                new Vector3(-hx, -hy, -hz),
                new Vector3(hx, -hy, -hz),
                new Vector3(hx, hy, -hz),
                new Vector3(-hx, hy, -hz),
                new Vector3(-hx, -hy, hz),
                new Vector3(hx, -hy, hz),
                new Vector3(hx, hy, hz),
                new Vector3(-hx, hy, hz)
            };

            var vertices = new System.Collections.Generic.List<Vector3>();
            var indices = new System.Collections.Generic.List<int>();

            AddLine(vertices, indices, corners[0], corners[1]);
            AddLine(vertices, indices, corners[1], corners[2]);
            AddLine(vertices, indices, corners[2], corners[3]);
            AddLine(vertices, indices, corners[3], corners[0]);

            AddLine(vertices, indices, corners[4], corners[5]);
            AddLine(vertices, indices, corners[5], corners[6]);
            AddLine(vertices, indices, corners[6], corners[7]);
            AddLine(vertices, indices, corners[7], corners[4]);

            AddLine(vertices, indices, corners[0], corners[4]);
            AddLine(vertices, indices, corners[1], corners[5]);
            AddLine(vertices, indices, corners[2], corners[6]);
            AddLine(vertices, indices, corners[3], corners[7]);

            return BuildLineMesh(vertices, indices);
        }

        private static ArrayMesh? BuildLineMesh(System.Collections.Generic.List<Vector3> vertices, System.Collections.Generic.List<int> indices)
        {
            if (vertices.Count == 0) return null;
            var mesh = new ArrayMesh();
            var arrays = new global::Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
            // the binding stands a fresh container in for each one left out and holds none of them during the native
            // call, a collection then can free one under the engine. ours, kept alive past it like MeshLodCache -xlinka
            var noShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();
            var noLods = new global::Godot.Collections.Dictionary();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays, noShapes, noLods);
            System.GC.KeepAlive(arrays);
            System.GC.KeepAlive(noShapes);
            System.GC.KeepAlive(noLods);
            return mesh;
        }

        private static void AddLine(System.Collections.Generic.List<Vector3> vertices, System.Collections.Generic.List<int> indices, Vector3 from, Vector3 to)
        {
            int start = vertices.Count;
            vertices.Add(from);
            vertices.Add(to);
            indices.Add(start);
            indices.Add(start + 1);
        }

        // true when it wrote a new pose
        private bool UpdateTransform()
        {
            if (_bodyNode == null || !GodotObject.IsInstanceValid(_bodyNode))
                return false;

            var slotNode = slotHook?.GeneratedNode3D;
            if (slotNode == null)
                return false;

            // shape dimensions already include scale, only send position and rotation - xlinka
            // avoid unchanged static-body writes which reinsert the broadphase and wake contacts - xlinka
            // read the slot because a new nodes transform can lag a frame - xlinka
            var globalPos = Owner.Slot.GlobalPosition;
            var globalRot = Owner.Slot.GlobalRotation;
            var position = new Vector3(globalPos.x, globalPos.y, globalPos.z);
            var rotation = new Quaternion(globalRot.x, globalRot.y, globalRot.z, globalRot.w);

            if (position == _lastBodyPosition && rotation == _lastBodyRotation)
                return false;

            _lastBodyPosition = position;
            _lastBodyRotation = rotation;

            // one write for both, each separate write notifies the physics server and every bloody node under the body
            if (slotNode.IsInsideTree())
                _bodyNode.GlobalTransform = new Transform3D(new Basis(rotation), position);
            else
                _bodyNode.Transform = new Transform3D(new Basis(rotation), position);
            return true;
        }

        public override void Destroy(bool destroyingWorld)
        {
            NoteSolidPending(false);
            DestroyBody(!destroyingWorld);
            base.Destroy(destroyingWorld);
        }

        private void DestroyBody(bool queueFree)
        {
            if (_registeredRid.IsValid)
            {
                (Owner?.World?.Hook as WorldHook)?.ClearQueryRules(_registeredRid);
                (Owner?.World?.Hook as WorldHook)?.UnregisterBody(_registeredSlot, _registeredRid);
                _registeredRid = default;
                _registeredSlot = null;
            }
            // a new body starts on godots defaults, layer 1 mask 1 visible, so the caches must not claim those were pushed
            _lastEnabled = false;
            _lastLayer = uint.MaxValue;
            _lastMask = uint.MaxValue;
            _lastBodyPosition = new Vector3(float.NaN, float.NaN, float.NaN);
            _lastBodyRotation = new Quaternion(float.NaN, float.NaN, float.NaN, float.NaN);
            _lastQueryRules = -1;
            _kind = BodyKind.None;
            _bake.Clear();
            ReleaseSurface();

            if (_debugMesh != null && GodotObject.IsInstanceValid(_debugMesh) && queueFree)
            {
                _debugMesh.QueueFree();
            }

            if (_collisionShape != null && GodotObject.IsInstanceValid(_collisionShape) && queueFree)
            {
                _collisionShape.QueueFree();
            }

            if (_bodyNode != null && GodotObject.IsInstanceValid(_bodyNode) && queueFree)
            {
                _bodyNode.QueueFree();
            }

            _debugMesh = null!;
            _collisionShape = null!;
            _bodyNode = null!;
            _shape = null!;
        }
    }
}
