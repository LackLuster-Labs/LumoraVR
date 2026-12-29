// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// bends a deformable mesh with a box of points around it, each vertex follows the eight points of its cell
// a point sits on its grid spot or on its handle and swings there on a spring when Elasticity is above zero
// sits on the slot whose renderer draws the mesh, that slots space is the mesh's space
// solved on every machine on its own, only the handles are shared - xlinka
[ComponentCategory("Physics/Dynamic Bones")]
[DefaultUpdateOrder(2000)]
public class LatticeDeformer : Component
{
    public readonly SyncRef<DeformableMesh> Mesh;

    // cells per axis, 1 to 6
    public readonly Sync<int3> Divisions;

    // the box in this slots space, zero size fits the mesh with a little room
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;

    // one per point, x fastest then y then z. a set handle is where its point goes, an empty entry keeps the grid spot
    public readonly SyncRefList<Slot> Handles;

    // points on the box faces never move so the mesh outside the box stays joined to the inside
    public readonly Sync<bool> PinEdges;

    // spring pull toward each points spot, 0 = no swing, points sit on their spots
    [Group("Jiggle")]
    public readonly Sync<float> Elasticity;

    [Group("Jiggle")]
    public readonly Sync<float> Damping;

    // 0..1, how rigidly the slots motion carries the points, 1 = no lag
    [Group("Jiggle")]
    public readonly Sync<float> Inertia;

    // scales with the slot like the mesh so a scaled lattice sags the same
    [Group("Jiggle")]
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float3> Gravity;

    [Group("Collision")]
    public readonly SyncRefList<ISpringCollider> Colliders;

    // scaled with the slot
    [Group("Collision")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PointRadius;

    private const int MostCells = 6;
    private const float MaxStepTime = 0.25f;
    private const int MaxSteps = 40;
    // a slot moving faster than this in a frame jumped there, the points go with it instead of whipping behind
    private const float TeleportSpeed = 30f;
    private const float MinJump = 0.1f;
    private const string HandleName = "Lattice Point";

    private DeformableMesh? _watched;
    private bool _layoutDirty = true;
    private int _builtVersion = -1;
    private int _builtVertices = -1;

    private int3 _cells;
    private int _pointCount;
    private float3 _boxMin, _boxSize;
    private float3[] _rest = Array.Empty<float3>();
    private bool[] _pinned = Array.Empty<bool>();
    private float3[] _pos = Array.Empty<float3>();
    private float3[] _vel = Array.Empty<float3>();
    private float3[] _lastTarget = Array.Empty<float3>();
    private float3[] _shift = Array.Empty<float3>();
    private float3[] _uploaded = Array.Empty<float3>();
    private bool _seeded;
    private bool _forceUpload;

    // per base vertex, the cells first point and where in the cell it sits. -1 = outside the box, never moves
    private int[] _vertexCell = Array.Empty<int>();
    private float3[] _vertexAt = Array.Empty<float3>();
    private float3[] _out = Array.Empty<float3>();

    // this mesh was bent by us and still is
    private DeformableMesh? _bentMesh;

    private SpringColliderShape[] _shapes = new SpringColliderShape[4];
    private int _shapeCount;

    public LatticeDeformer()
    {
        Mesh = new SyncRef<DeformableMesh>(this);
        Divisions = new Sync<int3>(this, new int3(2, 2, 2));
        Size = new Sync<float3>(this, float3.Zero);
        Offset = new Sync<float3>(this, float3.Zero);
        Handles = new SyncRefList<Slot>(this);
        PinEdges = new Sync<bool>(this, true);
        Elasticity = new Sync<float>(this, 0f);
        Damping = new Sync<float>(this, 5f);
        Inertia = new Sync<float>(this, 0.2f);
        Gravity = new Sync<float3>(this, float3.Zero);
        Colliders = new SyncRefList<ISpringCollider>(this);
        PointRadius = new Sync<float>(this, 0.02f);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Mesh.OnChanged += _ => _layoutDirty = true;
        Divisions.OnChanged += _ => _layoutDirty = true;
        Size.OnChanged += _ => _layoutDirty = true;
        Offset.OnChanged += _ => _layoutDirty = true;
        PinEdges.OnChanged += _ => _layoutDirty = true;
    }

    // a renderer on this slot drawing a deformable mesh is the one to bend
    public override void OnAttach()
    {
        base.OnAttach();
        if (Mesh.Target != null || Slot == null)
            return;
        foreach (var component in Slot.Components)
        {
            if (component is MeshRenderer renderer && renderer.Mesh.Target is DeformableMesh deformable)
            {
                Mesh.Target = deformable;
                return;
            }
        }
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Release();
    }

    public override void OnDestroy()
    {
        Release();
        Watch(null);
        base.OnDestroy();
    }

    // the mesh goes back to its own shape and the points start again from their spots
    private void Release()
    {
        Unbend();
        _seeded = false;
        _forceUpload = true;
    }

    private void Unbend()
    {
        var bent = _bentMesh;
        _bentMesh = null;
        if (bent != null && !bent.IsDestroyed)
            bent.ResetPositions();
    }

    private void Watch(DeformableMesh? mesh)
    {
        if (ReferenceEquals(mesh, _watched))
            return;
        if (_watched != null)
            _watched.BaseChanged -= OnBaseChanged;
        if (_bentMesh != null && !ReferenceEquals(_bentMesh, mesh))
            Release();
        _watched = mesh;
        if (mesh != null)
            mesh.BaseChanged += OnBaseChanged;
        _layoutDirty = true;
    }

    private void OnBaseChanged(DeformableMesh mesh) => _layoutDirty = true;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var mesh = Mesh.Target;
        if (mesh != null && mesh.IsDestroyed)
            mesh = null;
        Watch(mesh);
        if (mesh == null || !mesh.HasBase)
            return;
        if (_layoutDirty || mesh.BaseVersion != _builtVersion || mesh.VertexCount != _builtVertices)
            Relayout(mesh);
        if (_pointCount == 0)
            return;
        Step(World?.Time.Delta ?? delta);
        Apply(mesh);
    }

    private int PointIndex(int i, int j, int k) => i + (_cells.x + 1) * (j + (_cells.y + 1) * k);

    // the grid from the box, and which cell every base vertex sits in
    private void Relayout(DeformableMesh? mesh)
    {
        _layoutDirty = false;
        var divisions = Divisions.Value;
        _cells = new int3(System.Math.Clamp(divisions.x, 1, MostCells), System.Math.Clamp(divisions.y, 1, MostCells),
            System.Math.Clamp(divisions.z, 1, MostCells));
        var positions = mesh != null && mesh.HasBase ? mesh.BasePositions : Array.Empty<float3>();
        _builtVersion = mesh?.BaseVersion ?? -1;
        _builtVertices = positions.Length;

        if (!TryBox(positions, out _boxMin, out _boxSize))
        {
            _pointCount = 0;
            _vertexCell = Array.Empty<int>();
            return;
        }

        int count = (_cells.x + 1) * (_cells.y + 1) * (_cells.z + 1);
        if (count != _pointCount)
        {
            _pointCount = count;
            _rest = new float3[count];
            _pinned = new bool[count];
            _pos = new float3[count];
            _vel = new float3[count];
            _lastTarget = new float3[count];
            _shift = new float3[count];
            _uploaded = new float3[count];
            _seeded = false;
        }
        bool pin = PinEdges.Value;
        for (int k = 0; k <= _cells.z; k++)
            for (int j = 0; j <= _cells.y; j++)
                for (int i = 0; i <= _cells.x; i++)
                {
                    int p = PointIndex(i, j, k);
                    _rest[p] = _boxMin + new float3(_boxSize.x * i / _cells.x, _boxSize.y * j / _cells.y, _boxSize.z * k / _cells.z);
                    _pinned[p] = pin && (i == 0 || j == 0 || k == 0 || i == _cells.x || j == _cells.y || k == _cells.z);
                }

        int n = positions.Length;
        if (_vertexCell.Length != n)
        {
            _vertexCell = new int[n];
            _vertexAt = new float3[n];
            _out = new float3[n];
        }
        const float Slack = 1e-5f;
        for (int v = 0; v < n; v++)
        {
            var u = positions[v] - _boxMin;
            u = new float3(u.x / _boxSize.x, u.y / _boxSize.y, u.z / _boxSize.z);
            if (u.x < -Slack || u.y < -Slack || u.z < -Slack || u.x > 1f + Slack || u.y > 1f + Slack || u.z > 1f + Slack)
            {
                _vertexCell[v] = -1;
                continue;
            }
            float gx = System.Math.Clamp(u.x, 0f, 1f) * _cells.x;
            float gy = System.Math.Clamp(u.y, 0f, 1f) * _cells.y;
            float gz = System.Math.Clamp(u.z, 0f, 1f) * _cells.z;
            int ci = System.Math.Min((int)gx, _cells.x - 1);
            int cj = System.Math.Min((int)gy, _cells.y - 1);
            int ck = System.Math.Min((int)gz, _cells.z - 1);
            _vertexCell[v] = PointIndex(ci, cj, ck);
            _vertexAt[v] = new float3(gx - ci, gy - cj, gz - ck);
        }
        _forceUpload = true;
    }

    private bool TryBox(float3[] positions, out float3 min, out float3 size)
    {
        var set = Size.Value;
        if (MathF.Abs(set.x) > 1e-6f || MathF.Abs(set.y) > 1e-6f || MathF.Abs(set.z) > 1e-6f)
        {
            size = new float3(MathF.Max(MathF.Abs(set.x), 1e-5f), MathF.Max(MathF.Abs(set.y), 1e-5f), MathF.Max(MathF.Abs(set.z), 1e-5f));
            min = Offset.Value - size * 0.5f;
            return true;
        }
        if (positions.Length == 0)
        {
            min = size = float3.Zero;
            return false;
        }
        float3 low = positions[0], high = positions[0];
        for (int i = 1; i < positions.Length; i++)
        {
            var p = positions[i];
            low = new float3(MathF.Min(low.x, p.x), MathF.Min(low.y, p.y), MathF.Min(low.z, p.z));
            high = new float3(MathF.Max(high.x, p.x), MathF.Max(high.y, p.y), MathF.Max(high.z, p.z));
        }
        // a flat mesh still gets a box with some depth
        var extent = high - low;
        float room = MathF.Max(MathF.Max(extent.x, MathF.Max(extent.y, extent.z)) * 0.02f, 1e-3f);
        var pad = new float3(room, room, room);
        min = low - pad;
        size = extent + pad * 2f;
        return true;
    }

    private float3 Spot(int point)
    {
        if (point < Handles.Count && Handles[point] is { IsDestroyed: false } handle)
            return Slot.GlobalPointToLocal(handle.GlobalPosition);
        return _rest[point];
    }

    private void Step(float frame)
    {
        var slot = Slot;
        float dt = System.Math.Clamp(frame, 1e-4f, MaxStepTime);
        var gs = slot.GlobalScale;
        float scale = MathF.Max((MathF.Abs(gs.x) + MathF.Abs(gs.y) + MathF.Abs(gs.z)) / 3f, 1e-4f);
        float pull = MathF.Max(Elasticity.Value, 0f);
        bool swings = pull > 0f;
        float damping = MathF.Max(Damping.Value, 0f);
        float inertia = System.Math.Clamp(Inertia.Value, 0f, 1f);
        floatQ personFrame = slot.ActiveUserRoot?.PersonFrame ?? floatQ.Identity;
        float3 gravity = personFrame * Gravity.Value * scale;
        float radius = MathF.Max(PointRadius.Value, 0f) * scale;
        float jump = MathF.Max(TeleportSpeed * frame, MinJump * scale);
        // a point never strays further than the box is across, a runaway spring stays in sight
        float reach = (_boxSize * scale).Length;
        int steps = System.Math.Clamp((int)MathF.Ceiling(MathF.Max(dt * 60f - 0.25f, dt * MathF.Sqrt(pull) / 1.2f)), 1, MaxSteps);
        float step = dt / steps;
        float keep = MathF.Exp(-damping * step);
        GatherShapes();

        for (int p = 0; p < _pointCount; p++)
        {
            if (_pinned[p])
            {
                _pos[p] = slot.LocalPointToGlobal(_rest[p]);
                _vel[p] = float3.Zero;
                _lastTarget[p] = _pos[p];
                _shift[p] = float3.Zero;
                continue;
            }

            var target = slot.LocalPointToGlobal(Spot(p));
            ref var pos = ref _pos[p];
            ref var vel = ref _vel[p];
            if (!_seeded || (target - _lastTarget[p]).LengthSquared > jump * jump || !swings)
            {
                pos = target;
                vel = float3.Zero;
            }
            else
            {
                pos += (target - _lastTarget[p]) * inertia;
                for (int s = 0; s < steps; s++)
                {
                    var force = (target - pos) * pull + gravity;
                    vel *= keep;
                    vel += force * step;
                    pos += vel * step;
                }
            }
            _lastTarget[p] = target;

            if (_shapeCount > 0)
            {
                var free = pos;
                for (int c = 0; c < _shapeCount; c++)
                    _shapes[c].Resolve(ref pos, radius);
                // the push comes out of the velocity heading into it, sliding along stays
                var pushed = pos - free;
                float length = pushed.Length;
                if (length > 1e-7f)
                {
                    var normal = pushed / length;
                    float into = float3.Dot(vel, normal);
                    if (into < 0f)
                        vel -= normal * into;
                }
            }

            var away = pos - target;
            if (!float.IsFinite(away.x) || !float.IsFinite(away.y) || !float.IsFinite(away.z))
            {
                pos = target;
                vel = float3.Zero;
            }
            else if (away.LengthSquared > reach * reach)
            {
                pos = target + away.Normalized * reach;
            }
            _shift[p] = slot.GlobalPointToLocal(pos) - _rest[p];
        }
        _seeded = true;
    }

    private void GatherShapes()
    {
        _shapeCount = 0;
        int count = Colliders.Count;
        if (count == 0)
            return;
        if (_shapes.Length < count)
            _shapes = new SpringColliderShape[count];
        foreach (var collider in Colliders)
        {
            if (collider != null && collider.TryGetShape(out var shape))
                _shapes[_shapeCount++] = shape;
        }
    }

    // only when a point moved since the last upload, a settled lattice costs no mesh rebuild
    private void Apply(DeformableMesh mesh)
    {
        float tolerance = MathF.Max(MathF.Max(_boxSize.x, MathF.Max(_boxSize.y, _boxSize.z)) * 1e-6f, 1e-8f);
        bool changed = _forceUpload;
        bool still = true;
        for (int p = 0; p < _pointCount; p++)
        {
            var d = _shift[p];
            if (MathF.Abs(d.x) > tolerance || MathF.Abs(d.y) > tolerance || MathF.Abs(d.z) > tolerance)
                still = false;
            var was = _uploaded[p];
            if (MathF.Abs(d.x - was.x) > tolerance || MathF.Abs(d.y - was.y) > tolerance || MathF.Abs(d.z - was.z) > tolerance)
                changed = true;
        }
        if (!changed)
            return;
        _forceUpload = false;
        Array.Copy(_shift, _uploaded, _pointCount);

        if (still)
        {
            Unbend();
            return;
        }

        var positions = mesh.BasePositions;
        int n = System.Math.Min(positions.Length, _vertexCell.Length);
        int sx = _cells.x + 1;
        int sxy = sx * (_cells.y + 1);
        var shift = _shift;
        for (int v = 0; v < n; v++)
        {
            int c = _vertexCell[v];
            if (c < 0)
            {
                _out[v] = positions[v];
                continue;
            }
            var t = _vertexAt[v];
            var x00 = shift[c] + (shift[c + 1] - shift[c]) * t.x;
            var x10 = shift[c + sx] + (shift[c + sx + 1] - shift[c + sx]) * t.x;
            var x01 = shift[c + sxy] + (shift[c + sxy + 1] - shift[c + sxy]) * t.x;
            var x11 = shift[c + sxy + sx] + (shift[c + sxy + sx + 1] - shift[c + sxy + sx]) * t.x;
            var y0 = x00 + (x10 - x00) * t.y;
            var y1 = x01 + (x11 - x01) * t.y;
            _out[v] = positions[v] + y0 + (y1 - y0) * t.z;
        }
        mesh.UpdatePositions(_out);
        _bentMesh = mesh;
    }

    // a child slot on every point that can move, in the handle list in point order, empty for the pinned ones
    [SyncMethod]
    public void MakeHandles()
    {
        if (Slot == null)
            return;
        var mesh = Mesh.Target;
        Relayout(mesh != null && !mesh.IsDestroyed ? mesh : null);
        if (_pointCount == 0)
            return;
        ClearHandles();
        for (int k = 0; k <= _cells.z; k++)
            for (int j = 0; j <= _cells.y; j++)
                for (int i = 0; i <= _cells.x; i++)
                {
                    int p = PointIndex(i, j, k);
                    if (_pinned[p])
                    {
                        Handles.Add(null);
                        continue;
                    }
                    var handle = Slot.AddSlot($"{HandleName} {i} {j} {k}");
                    handle.LocalPosition.Value = _rest[p];
                    Handles.Add(handle);
                }
    }

    // only the handle slots MakeHandles put here go, a slot named in by hand stays
    [SyncMethod]
    public void ClearHandles()
    {
        foreach (var handle in Handles)
        {
            if (handle != null && !handle.IsDestroyed && ReferenceEquals(handle.Parent, Slot)
                && handle.SlotName.Value.StartsWith(HandleName, StringComparison.Ordinal))
                handle.Destroy();
        }
        Handles.Clear();
    }
}
