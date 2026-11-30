// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Core.Physics;

namespace Lumora.Godot.Helpers;

internal sealed class ColliderShapeBake
{
    public Shape3D? Shape { get; private set; }

    // height field is one unit per sample so the node takes the sample spacing as uniform scale, sits at the grid
    // centre and turns 90 degrees when that lines the grids diagonal up with the physics engines. null for other shapes
    public Transform3D? HeightFieldFrame { get; private set; }

    // a mesh or hull shape is built near the object's scale, see ShapeBuildScale. the caller puts this on the
    // shape's own transform for the rest, one for everything else
    public Vector3 ShapeScale { get; private set; } = Vector3.One;

    // build scale asked for last and the one the shape up now was built at
    private Vector3 _held;
    private Vector3 _shown = Vector3.One;

    // Patched builds cook on workers and retain the old Shape until apply; new colliders have no shape meanwhile. - xlinka
    // Ready runs on the worker and may only request an apply; stock engines build inline. - xlinka
    public System.Action? Ready { get; set; }

    public bool Building => _track?.Building ?? false;

    private ShapeBuildTrack? _track;

    private float3[]? _meshSource;
    private int _meshIndexCount;
    // cleared meshes hand their arrays to the next build, same array != same data, compare the clear count
    private int _meshClearCount = -1;
    // and most procedural meshes rebuild straight into the same arrays without clearing, so their build count too
    private int _meshVersion = -1;
    private Vector3 _scale;
    private MeshForm _meshForm;
    // whether the last build was allowed a height field, a body that stops being static gets a mesh again
    private bool _fieldAsked;
    private int _hullVersion = -1;
    private int _hullCount = -1;
    // last cook came out empty for these inputs, every triangle zero area like a part scaled to zero to hide it
    // cached like a shape or the same empty mesh gets recooked on every bloody move
    private bool _cookedEmpty;

    private List<float3>? _points;
    private List<float3>? _hull;
    private List<int>? _hullIndices;

    private enum MeshForm { None, Trimesh, Convex, Hulled }

    public void Clear()
    {
        Shape = null;
        HeightFieldFrame = null;
        ShapeScale = Vector3.One;
        _held = default;
        _shown = Vector3.One;
        _fieldAsked = false;
        _meshSource = null;
        _meshClearCount = -1;
        _meshVersion = -1;
        _cookedEmpty = false;
        _meshForm = MeshForm.None;
        _hullVersion = -1;
        _hullCount = -1;
        _track?.Clear();
        // the engine frees its servers once the worlds are gone, no worker may be inside a call by then
        if (Lumora.Core.Engine.Current is { IsShuttingDown: true })
            ShapeBuildQueue.Close(System.TimeSpan.FromSeconds(2));
    }

    private ShapeBuildTrack Track => _track ??= new ShapeBuildTrack(() => Ready?.Invoke());

    private static int VersionOf(Lumora.Core.Components.MeshCollider collider)
        => (collider.Mesh.Target as ProceduralMesh)?.GeometryVersion ?? -1;

    private Vector3 BuildScaleFor(Vector3 scale) => ToVector3(ShapeBuildScale.Of(ToFloat3(scale), ToFloat3(_held)));

    private Shape3D? Stretched(Vector3 scale)
    {
        ShapeScale = Shape == null ? Vector3.One : ToVector3(ShapeBuildScale.Stretch(ToFloat3(scale), ToFloat3(_shown)));
        return Shape;
    }

    private static Vector3 ToVector3(float3 v) => new(v.x, v.y, v.z);

    // simulated = the body only takes convex shapes so meshes get hulled and a lone triangle gives nothing
    // null when theres nothing to collide with yet, mesh decoding or hull under four points, and the caller drops the
    // shape, never keeps a stale one
    public Shape3D? Build(Collider collider, Vector3 scale, bool simulated, out bool changed, bool heightField = false)
    {
        switch (collider)
        {
            case Lumora.Core.Components.MeshCollider mesh:
                return BuildMesh(mesh, scale, simulated, out changed, heightField);
            case ConvexHullCollider hull:
                return BuildHull(hull, scale, out changed);
            case TriangleCollider when simulated:
                changed = Shape != null;
                Clear();
                return null;
        }

        var primitive = ColliderShapeScaling.Update(collider, scale, Shape, out changed);
        Shape = primitive;
        ShapeScale = Vector3.One;
        return primitive;
    }

    public bool WouldCook(Collider collider, Vector3 scale, bool simulated, bool heightField = false)
    {
        if (collider is not Lumora.Core.Components.MeshCollider meshCollider || EngineShapeBuilds.On)
            return false;
        PhosMesh? mesh = ConvexHullPointSource.GetMesh(meshCollider.Mesh.Target);
        if (mesh == null || mesh.VertexCount == 0)
            return false;
        var form = meshCollider.Convex.Value ? MeshForm.Convex : simulated ? MeshForm.Hulled : MeshForm.Trimesh;
        int totalIndexCount = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh.Topology == PhosTopology.Triangles)
                totalIndexCount += submesh.IndexCount;
        }
        var build = BuildScaleFor(scale);
        if ((Shape != null || _cookedEmpty) && ReferenceEquals(_meshSource, mesh.RawPositions) && _meshClearCount == mesh.ClearCount
            && _meshVersion == VersionOf(meshCollider) && _meshIndexCount == totalIndexCount && _scale == build && _meshForm == form
            && _fieldAsked == heightField)
            return false;
        return !(KeyOf(meshCollider, build, form) is { } key && Cooked(key) != null);
    }

    // A COOKED LOADED MESH IS SHARED
    // keyed by address and import options, held weakly. a generated mesh changes in place and never gets shared -xlinka
    private readonly record struct CookKey(string Url, object? Variant, Vector3 Scale, MeshForm Form, int Indices);

    private static readonly Dictionary<CookKey, System.WeakReference<Shape3D>> _cooked = new();

    private static CookKey? KeyOf(Lumora.Core.Components.MeshCollider collider, Vector3 scale, MeshForm form)
    {
        if (collider.Mesh.Target is not MeshProvider { Asset: { AssetURL: { } url, MeshData: { } data } asset })
            return null;
        // plain http links can change content after a reload, everything else is fixed bytes
        if ((url.Scheme == System.Uri.UriSchemeHttp || url.Scheme == System.Uri.UriSchemeHttps) && !url.AbsolutePath.Contains("/content/"))
            return null;
        int indices = 0;
        foreach (var submesh in data.Submeshes)
        {
            if (submesh.Topology == PhosTopology.Triangles)
                indices += submesh.IndexCount;
        }
        return new CookKey(url.OriginalString, asset.TargetVariant, scale, form, indices);
    }

    private static Shape3D? Cooked(CookKey key)
        => _cooked.TryGetValue(key, out var weak) && weak.TryGetTarget(out var shape) && GodotObject.IsInstanceValid(shape) ? shape : null;

    private static void KeepCooked(CookKey key, Shape3D shape)
    {
        if (_cooked.Count >= 512)
        {
            var dead = new List<CookKey>();
            foreach (var pair in _cooked)
            {
                if (!pair.Value.TryGetTarget(out var held) || !GodotObject.IsInstanceValid(held))
                    dead.Add(pair.Key);
            }
            foreach (var gone in dead)
                _cooked.Remove(gone);
        }
        _cooked[key] = new System.WeakReference<Shape3D>(shape);
    }

    // what a worker build answers to, any change means another build. arrays count as the same only when they are
    // the same object, like the checks on this thread
    private readonly record struct MeshWants(PhosMesh Mesh, float3[] Source, int Clears, int Version, int Indices, int Vertices,
        Vector3 Scale, MeshForm Form, bool Field);

    private readonly record struct HullWants(ConvexHullCollider Collider, int Version, int Count, Vector3 Scale);

    // colliders on the same loaded mesh share one build, a static one can come out a height field so it shares apart
    private readonly record struct ShareKey(CookKey Key, bool Field);

    private sealed record Built(ShapeBuildKind Kind, Transform3D? Frame, CookKey? Key, Vector3 Scale);

    private sealed record Landed(Shape3D Shape, Transform3D? Frame, CookKey? Key, Vector3 Scale);

    // main thread, the first collider to land a build turns its ticket into the shape everyone waiting shares
    private static object? MakeLanded(long ticket, object? extra)
    {
        if (extra is not Built built)
        {
            ShapeBuildQueue.FreeTicket(ticket);
            return null;
        }
        Shape3D shape = built.Kind switch
        {
            ShapeBuildKind.Mesh => new ConcavePolygonShape3D { BackfaceCollision = true },
            ShapeBuildKind.Field => new HeightMapShape3D(),
            _ => new ConvexPolygonShape3D(),
        };
        if (!EngineShapeBuilds.Hand(shape, ticket))
        {
            shape.Dispose();
            EngineShapeBuilds.Refused();
            return null;
        }
        return new Landed(shape, built.Frame, built.Key, built.Scale);
    }

    // Immutable loaded meshes lend arrays; procedural meshes need copies before worker access. Keep triangle lists only and clamp vertex count to array capacity. - xlinka
    private sealed class MeshSnapshot
    {
        public float3[] Positions = System.Array.Empty<float3>();
        public int VertexCount;
        public int[][] Triangles = System.Array.Empty<int[]>();
        public int[] TriangleCounts = System.Array.Empty<int>();
        public int SubmeshCount;
        public int IndexCount;

        public static MeshSnapshot Of(PhosMesh mesh, bool copy, bool indices)
        {
            var positions = mesh.RawPositions ?? System.Array.Empty<float3>();
            int count = System.Math.Min(mesh.VertexCount, positions.Length);
            var snapshot = new MeshSnapshot
            {
                VertexCount = count,
                Positions = copy ? positions[..count] : positions,
                SubmeshCount = mesh.Submeshes.Count,
            };
            if (!indices)
                return snapshot;
            int lists = 0;
            foreach (var submesh in mesh.Submeshes)
            {
                if (submesh.Topology == PhosTopology.Triangles)
                    lists++;
            }
            snapshot.Triangles = new int[lists][];
            snapshot.TriangleCounts = new int[lists];
            int at = 0;
            foreach (var submesh in mesh.Submeshes)
            {
                if (submesh.Topology != PhosTopology.Triangles)
                    continue;
                var raw = submesh.RawIndices ?? System.Array.Empty<int>();
                int n = System.Math.Min(submesh.IndexCount, raw.Length);
                snapshot.Triangles[at] = copy ? raw[..n] : raw;
                snapshot.TriangleCounts[at] = n;
                snapshot.IndexCount += n;
                at++;
            }
            return snapshot;
        }
    }

    private Shape3D? BuildMeshOffThread(Lumora.Core.Components.MeshCollider collider, PhosMesh mesh, Vector3 build, MeshForm form,
        bool heightField, int totalIndexCount, int version, out bool changed)
    {
        changed = false;
        bool field = form == MeshForm.Trimesh && heightField;
        var key = KeyOf(collider, build, form);
        // another collider on the same loaded mesh already has it
        if (!field && key is { } known && Cooked(known) is { } cooked)
        {
            _track?.Clear();
            if (!ReferenceEquals(Shape, cooked))
            {
                Shape = cooked;
                HeightFieldFrame = null;
                changed = true;
            }
            _shown = build;
            return Shape;
        }

        var wants = new MeshWants(mesh, mesh.RawPositions, mesh.ClearCount, version, totalIndexCount, mesh.VertexCount, build, form, field);
        object? share = key is { } shared ? new ShareKey(shared, field) : null;
        bool copy = collider.Mesh.Target is ProceduralMesh;
        if (!Track.Update(wants, share, () => CaptureMesh(mesh, copy, build, form, field, key), MakeLanded))
            return Shape;

        // a build that came out empty keeps whatever shape was up, same as a cook on this thread
        if (Track.Shape is not Landed landed)
            return Shape;
        if (landed.Key is { } fresh && landed.Frame == null)
            KeepCooked(fresh, landed.Shape);
        if (!ReferenceEquals(Shape, landed.Shape))
        {
            Shape = landed.Shape;
            HeightFieldFrame = landed.Frame;
            _shown = landed.Scale;
            changed = true;
        }
        return Shape;
    }

    private static System.Func<ShapeBuildData?> CaptureMesh(PhosMesh mesh, bool copy, Vector3 build, MeshForm form, bool field, CookKey? key)
    {
        var snapshot = MeshSnapshot.Of(mesh, copy, form == MeshForm.Trimesh);
        return () => PrepareMesh(snapshot, build, form, field, key);
    }

    // worker
    private static ShapeBuildData? PrepareMesh(MeshSnapshot mesh, Vector3 build, MeshForm form, bool field, CookKey? key)
    {
        if (field && HeightFieldData(mesh, build, out var heights, out int side, out var frame))
        {
            return new ShapeBuildData
            {
                Kind = ShapeBuildKind.Field,
                Heights = heights,
                Width = side,
                Depth = side,
                Extra = new Built(ShapeBuildKind.Field, frame, null, build),
            };
        }
        float3[]? points = form switch
        {
            MeshForm.Convex => ConvexPoints(mesh.Positions, mesh.VertexCount, build),
            MeshForm.Hulled => HullPoints(mesh.Positions, mesh.VertexCount, build, new List<float3>(), new List<float3>(), new List<int>()),
            _ => TrimeshFaces(mesh, build),
        };
        if (points == null)
            return null;
        var kind = form == MeshForm.Trimesh ? ShapeBuildKind.Mesh : ShapeBuildKind.Hull;
        return new ShapeBuildData
        {
            Kind = kind,
            Points = points,
            Count = points.Length,
            BackFaces = kind == ShapeBuildKind.Mesh,
            Extra = new Built(kind, null, key, build),
        };
    }

    private Shape3D? BuildMesh(Lumora.Core.Components.MeshCollider collider, Vector3 scale, bool simulated, out bool changed, bool heightField)
    {
        changed = false;
        PhosMesh? mesh = ConvexHullPointSource.GetMesh(collider.Mesh.Target);
        int vertexCount = mesh?.VertexCount ?? 0;
        if (mesh == null || vertexCount == 0)
        {
            // a procedural mesh that built to nothing, a hull of points on one line say, really is empty and the old
            // shape has to go. anything else is still decoding, keep the current shape until the data lands and the
            // collider reapplies
            if (mesh != null && collider.Mesh.Target is ProceduralMesh && Shape != null)
            {
                Clear();
                changed = true;
                return null;
            }
            return Stretched(scale);
        }

        var form = collider.Convex.Value ? MeshForm.Convex : simulated ? MeshForm.Hulled : MeshForm.Trimesh;

        int totalIndexCount = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh.Topology == PhosTopology.Triangles)
                totalIndexCount += submesh.IndexCount;
        }

        int version = VersionOf(collider);
        var build = BuildScaleFor(scale);
        _held = build;
        if (EngineShapeBuilds.On)
        {
            BuildMeshOffThread(collider, mesh, build, form, heightField, totalIndexCount, version, out changed);
            if (EngineShapeBuilds.On)
                return Stretched(scale);
        }
        // the engine turned a build down or is going away, this collider builds here from now on
        _track?.Clear();

        if ((Shape != null || _cookedEmpty) && ReferenceEquals(_meshSource, mesh.RawPositions) && _meshClearCount == mesh.ClearCount
            && _meshVersion == version && _meshIndexCount == totalIndexCount && _scale == build && _meshForm == form
            && _fieldAsked == heightField)
            return Stretched(scale);

        var positions = mesh.RawPositions;
        Transform3D? frame = null;
        Shape3D? built = form == MeshForm.Trimesh && heightField ? HeightFieldOf(mesh, build, out frame) : null;
        var key = built == null ? KeyOf(collider, build, form) : null;
        built ??= key is { } known ? Cooked(known) : null;
        if (built == null)
        {
            built = form switch
            {
                MeshForm.Convex => ConvexOf(positions, vertexCount, build),
                MeshForm.Hulled => HullOf(mesh, build),
                _ => TrimeshOf(mesh, totalIndexCount, build),
            };
            if (built != null && key is { } fresh)
                KeepCooked(fresh, built);
        }
        _meshSource = positions;
        _meshIndexCount = totalIndexCount;
        _meshClearCount = mesh.ClearCount;
        _meshVersion = version;
        _scale = build;
        _meshForm = form;
        _fieldAsked = heightField;
        _cookedEmpty = built == null;
        if (built == null)
            return Stretched(scale);

        Shape = built;
        HeightFieldFrame = frame;
        _shown = build;
        changed = true;
        _hullVersion = -1;
        return Stretched(scale);
    }

    // Regular grids with a consistent diagonal use a cheaper, one-sided height field. Omit downward skirt walls; all other meshes retain triangle collision. - xlinka
    private static HeightMapShape3D? HeightFieldOf(PhosMesh mesh, Vector3 scale, out Transform3D? frame)
    {
        frame = null;
        if (mesh.Submeshes.Count != 1 || mesh.Submeshes[0].Topology != PhosTopology.Triangles
            || !HeightFieldData(MeshSnapshot.Of(mesh, false, true), scale, out var heights, out int side, out var placed))
            return null;
        frame = placed;
        return new HeightMapShape3D { MapWidth = side, MapDepth = side, MapData = heights };
    }

    // pure maths on the snapshot, a worker runs it too
    private static bool HeightFieldData(MeshSnapshot mesh, Vector3 scale, out float[] heights, out int side, out Transform3D frame)
    {
        heights = System.Array.Empty<float>();
        side = 0;
        frame = default;
        if (mesh.SubmeshCount != 1 || mesh.Triangles.Length != 1)
            return false;
        var p = mesh.Positions;
        int count = mesh.VertexCount;
        if (count < 9)
            return false;
        Vector3 At(int i) => new Vector3(p[i].x * scale.X, p[i].y * scale.Y, p[i].z * scale.Z);

        var origin = At(0);
        float stepX = At(1).X - origin.X;
        float tolerance = Mathf.Abs(stepX) * 1e-3f;
        if (!(Mathf.Abs(stepX) > 1e-6f) || Mathf.Abs(At(1).Z - origin.Z) > tolerance)
            return false;
        int columns = 2;
        while (columns < count && Mathf.Abs(At(columns).Z - origin.Z) <= tolerance
            && Mathf.Abs(At(columns).X - (origin.X + stepX * columns)) <= tolerance)
            columns++;
        if (columns < 3 || columns * 2 > count)
            return false;
        float stepZ = At(columns).Z - origin.Z;
        if (Mathf.Abs(Mathf.Abs(stepZ) - Mathf.Abs(stepX)) > tolerance)
            return false;
        int rows = 1;
        while ((rows + 1) * columns <= count && RowHolds(rows))
            rows++;
        // only square grids of 2^n + 1 samples a side, what the terrain import makes
        if (rows != columns || ((columns - 1) & (columns - 2)) != 0)
            return false;
        bool RowHolds(int r)
        {
            for (int i = 0; i < columns; i++)
            {
                var v = At(r * columns + i);
                if (Mathf.Abs(v.X - (origin.X + stepX * i)) > tolerance || Mathf.Abs(v.Z - (origin.Z + stepZ * r)) > tolerance)
                    return false;
            }
            return true;
        }

        // every cell cut once along the same diagonal, every other triangle is skirt, a corner off the grid
        int grid = columns * rows;
        var indices = mesh.Triangles[0];
        int indexCount = mesh.TriangleCounts[0];
        var halves = new byte[(columns - 1) * (rows - 1)];
        int gridTriangles = 0;
        for (int t = 0; t + 2 < indexCount; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count)
                return false;
            if (a >= grid || b >= grid || c >= grid)
                continue;
            int i0 = System.Math.Min(a % columns, System.Math.Min(b % columns, c % columns));
            int j0 = System.Math.Min(a / columns, System.Math.Min(b / columns, c / columns));
            if (i0 >= columns - 1 || j0 >= rows - 1)
                return false;
            int corner00 = j0 * columns + i0, corner10 = corner00 + 1, corner01 = corner00 + columns, corner11 = corner01 + 1;
            bool hasDiagonal = (a == corner10 || b == corner10 || c == corner10) && (a == corner01 || b == corner01 || c == corner01);
            if (!hasDiagonal)
                return false;
            int third = a != corner10 && a != corner01 ? a : b != corner10 && b != corner01 ? b : c;
            int half = third == corner00 ? 1 : third == corner11 ? 2 : 0;
            int cell = j0 * (columns - 1) + i0;
            if (half == 0 || (halves[cell] & half) != 0)
                return false;
            halves[cell] |= (byte)half;
            gridTriangles++;
        }
        if (gridTriangles != halves.Length * 2)
            return false;
        // a skirt corner stands under an edge sample
        for (int v = grid; v < count; v++)
        {
            var s = At(v);
            int i = (int)System.MathF.Round((s.X - origin.X) / stepX), j = (int)System.MathF.Round((s.Z - origin.Z) / stepZ);
            if (i < 0 || j < 0 || i >= columns || j >= rows || (i != 0 && j != 0 && i != columns - 1 && j != rows - 1))
                return false;
            var top = At(j * columns + i);
            if (Mathf.Abs(s.X - top.X) > tolerance || Mathf.Abs(s.Z - top.Z) > tolerance || s.Y > top.Y + tolerance)
                return false;
        }

        // the physics engine cuts each field cell from (x + 1, z) to (x, z + 1)
        // the grids own cut only matches when both axes or neither run backwards, else turn the field 90 degrees
        // (field x along grid z) so it does, fiddly as fuck
        bool backX = stepX < 0f, backZ = stepZ < 0f;
        bool straight = backX == backZ;
        float spacing = Mathf.Abs(stepX);
        heights = new float[grid];
        for (int j = 0; j < rows; j++)
        {
            for (int i = 0; i < columns; i++)
            {
                int u, w;
                if (straight)
                {
                    u = backX ? columns - 1 - i : i;
                    w = backZ ? rows - 1 - j : j;
                }
                else
                {
                    // field x along the grid's +z, field z along the grid's -x
                    u = backZ ? rows - 1 - j : j;
                    w = backX ? i : columns - 1 - i;
                }
                heights[w * columns + u] = At(j * columns + i).Y / spacing;
            }
        }
        var far = At(grid - 1);
        var centre = new Vector3((origin.X + far.X) * 0.5f, 0f, (origin.Z + far.Z) * 0.5f);
        var turn = straight ? Basis.Identity : new Basis(Vector3.Up, -Mathf.Pi * 0.5f);
        frame = new Transform3D(turn.Scaled(new Vector3(spacing, spacing, spacing)), centre);
        side = columns;
        return true;
    }

    // physics rejects degenerate or near-flat hulls, use a thin bounds box instead - xlinka
    private const float ThinnestSolid = 0.002f;

    private static float3 ToFloat3(Vector3 scale) => new(scale.X, scale.Y, scale.Z);

    // null when the bounds are not finite numbers, nothing sane to build then
    private static ConvexPolygonShape3D? ThinBoxOf(float3 min, float3 max, Vector3 scale) => HullShapeOf(ThinCorners(min, max, scale));

    private static ConvexPolygonShape3D? HullShapeOf(float3[]? points)
        => points == null ? null : new ConvexPolygonShape3D { Points = MemoryMarshal.Cast<float3, Vector3>(points).ToArray() };

    private static float3[]? ThinCorners(float3 min, float3 max, Vector3 scale)
    {
        var size = new Vector3((max.x - min.x) * scale.X, (max.y - min.y) * scale.Y, (max.z - min.z) * scale.Z).Abs();
        if (!size.IsFinite())
            return null;
        size = size.Max(Vector3.One * ThinnestSolid);
        var centre = (min + max) * 0.5f;
        var shifted = new Vector3(centre.x * scale.X, centre.y * scale.Y, centre.z * scale.Z);
        // box shape has no offset, so the bounds centre is baked into the hull points
        var half = size * 0.5f;
        var corners = new float3[8];
        for (int i = 0; i < 8; i++)
        {
            var corner = shifted + new Vector3(
                (i & 1) == 0 ? -half.X : half.X,
                (i & 2) == 0 ? -half.Y : half.Y,
                (i & 4) == 0 ? -half.Z : half.Z);
            corners[i] = new float3(corner.X, corner.Y, corner.Z);
        }
        return corners;
    }

    private static float3[]? ThinCorners(float3[] positions, int count, Vector3 scale)
    {
        bool any = false;
        float3 min = default, max = default;
        for (int i = 0; i < count; i++)
        {
            var p = positions[i];
            if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z))
                continue;
            if (!any)
            {
                min = max = p;
                any = true;
                continue;
            }
            min = new float3(System.MathF.Min(min.x, p.x), System.MathF.Min(min.y, p.y), System.MathF.Min(min.z, p.z));
            max = new float3(System.MathF.Max(max.x, p.x), System.MathF.Max(max.y, p.y), System.MathF.Max(max.z, p.z));
        }
        return any ? ThinCorners(min, max, scale) : null;
    }

    private static ConvexPolygonShape3D? ConvexOf(float3[] positions, int count, Vector3 scale) => HullShapeOf(ConvexPoints(positions, count, scale));

    private static float3[]? ConvexPoints(float3[] positions, int count, Vector3 scale)
    {
        if (!ConvexHullSolver.Spans(positions, count, ToFloat3(scale), ThinnestSolid))
            return ThinCorners(positions, count, scale);

        var points = new float3[count];
        for (int i = 0; i < count; i++)
        {
            var p = positions[i];
            points[i] = new float3(p.x * scale.X, p.y * scale.Y, p.z * scale.Z);
        }
        return points;
    }

    // fucking trimesh only works on static bodies so a mesh collider on a simulated body becomes its vertex hull,
    // solved here so every peer gets the same one
    // flat or degenerate mesh has no hull volume so it gets a thin box over its bounds instead
    private Shape3D? HullOf(PhosMesh mesh, Vector3 scale)
    {
        _points ??= new List<float3>();
        _hull ??= new List<float3>();
        _hullIndices ??= new List<int>();
        return HullShapeOf(HullPoints(mesh.RawPositions, mesh.VertexCount, scale, _points, _hull, _hullIndices));
    }

    private static float3[]? HullPoints(float3[] positions, int count, Vector3 scale, List<float3> sample, List<float3> hull, List<int> hullIndices)
    {
        sample.Clear();
        int stride = count > ConvexHullPointSource.MaxSourcePoints
            ? (count + ConvexHullPointSource.MaxSourcePoints - 1) / ConvexHullPointSource.MaxSourcePoints
            : 1;
        for (int i = 0; i < count; i += stride)
        {
            var p = positions[i];
            if (float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z))
                sample.Add(p);
        }

        var result = ConvexHullSolver.Solve(sample, 0f, hull, hullIndices);
        if (result == ConvexHullSolver.Result.Volume && ConvexHullSolver.Spans(hull, hull.Count, ToFloat3(scale), ThinnestSolid))
        {
            var points = new float3[hull.Count];
            for (int i = 0; i < hull.Count; i++)
            {
                var p = hull[i];
                points[i] = new float3(p.x * scale.X, p.y * scale.Y, p.z * scale.Z);
            }
            return points;
        }

        return ThinCorners(positions, count, scale);
    }

    private const float WeldDistanceSquared = 1e-4f * 1e-4f;
    // solver's near-zero test on a triangle's cross product, about 0.5 mm^2 of area
    private const float CrossNearZeroSquared = 1e-12f;

    private static ConcavePolygonShape3D? TrimeshOf(PhosMesh mesh, int totalIndexCount, Vector3 scale)
    {
        if (totalIndexCount == 0)
            return null;
        var faces = TrimeshFaces(MeshSnapshot.Of(mesh, false, true), scale);
        if (faces == null)
            return null;
        // imported geometry has no winding guarantee whatsoever, one-sided lets shit through every backwards face
        return new ConcavePolygonShape3D { Data = MemoryMarshal.Cast<float3, Vector3>(faces).ToArray(), BackfaceCollision = true };
    }

    // every usable triangle's three corners in body space, null when none is left
    private static float3[]? TrimeshFaces(MeshSnapshot mesh, Vector3 scale)
    {
        int totalIndexCount = mesh.IndexCount;
        if (totalIndexCount == 0)
            return null;

        var positions = mesh.Positions;
        int vertexCount = mesh.VertexCount;
        var faces = new float3[totalIndexCount];
        int write = 0;
        for (int list = 0; list < mesh.Triangles.Length; list++)
        {
            var indices = mesh.Triangles[list];
            int count = mesh.TriangleCounts[list];
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                // index past the vertex buffer corrupts the cook, drop the triangle
                if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount)
                    continue;
                var pa = new Vector3(positions[a].x * scale.X, positions[a].y * scale.Y, positions[a].z * scale.Z);
                var pb = new Vector3(positions[b].x * scale.X, positions[b].y * scale.Y, positions[b].z * scale.Z);
                var pc = new Vector3(positions[c].x * scale.X, positions[c].y * scale.Y, positions[c].z * scale.Z);
                // the solver welds corners under 0.1 mm apart and drops triangles left with no area
                // a mesh of nothing but those (part scaled to zero to hide it, tiny object with tons of triangles)
                // gets refused outright
                if ((pb - pa).LengthSquared() < WeldDistanceSquared || (pc - pb).LengthSquared() < WeldDistanceSquared
                    || (pa - pc).LengthSquared() < WeldDistanceSquared
                    || (pb - pa).Cross(pc - pa).LengthSquared() < CrossNearZeroSquared)
                    continue;
                faces[write++] = new float3(pa.X, pa.Y, pa.Z);
                faces[write++] = new float3(pb.X, pb.Y, pb.Z);
                faces[write++] = new float3(pc.X, pc.Y, pc.Z);
            }
        }
        if (write == 0)
            return null;
        if (write != totalIndexCount)
            System.Array.Resize(ref faces, write);
        return faces;
    }

    // hull is solved and cached in core so every peer collides with the same shape, this side only scales points into
    // body space
    // flat or squashed hulls get the thin box, no points at all is no shape, which beats a stale one
    private Shape3D? BuildHull(ConvexHullCollider collider, Vector3 scale, out bool changed)
    {
        changed = false;
        var hull = collider.GetHullPoints();
        var build = BuildScaleFor(scale);
        _held = build;
        if (EngineShapeBuilds.On)
        {
            BuildHullOffThread(collider, hull, build, out changed);
            if (EngineShapeBuilds.On)
                return Stretched(scale);
        }
        _track?.Clear();
        if (Shape != null && _hullVersion == collider.HullVersion && _hullCount == hull.Count && _scale == build)
            return Stretched(scale);

        Shape3D? built = null;
        if (ConvexHullSolver.Spans(hull, hull.Count, ToFloat3(build), ThinnestSolid))
        {
            var points = new Vector3[hull.Count];
            for (int i = 0; i < hull.Count; i++)
            {
                var p = hull[i];
                points[i] = new Vector3(p.x * build.X, p.y * build.Y, p.z * build.Z);
            }
            built = new ConvexPolygonShape3D { Points = points };
        }
        else if (collider.PointBounds is { } bounds)
        {
            built = ThinBoxOf(bounds.Min, bounds.Max, build);
        }

        if (built == null)
        {
            if (Shape != null)
            {
                Clear();
                changed = true;
            }
            return null;
        }

        Shape = built;
        _shown = build;
        changed = true;
        _hullVersion = collider.HullVersion;
        _hullCount = hull.Count;
        _scale = build;
        _meshForm = MeshForm.None;
        _meshSource = null;
        return Stretched(scale);
    }

    private Shape3D? BuildHullOffThread(ConvexHullCollider collider, IReadOnlyList<float3> hull, Vector3 build, out bool changed)
    {
        changed = false;
        var wants = new HullWants(collider, collider.HullVersion, hull.Count, build);
        if (!Track.Update(wants, null, () => CaptureHull(hull, collider.PointBounds, build), MakeLanded))
            return Shape;
        // no points at all is no shape, which beats a stale one
        var landed = Track.Shape as Landed;
        if (!ReferenceEquals(Shape, landed?.Shape))
        {
            Shape = landed?.Shape;
            HeightFieldFrame = null;
            _shown = landed?.Scale ?? Vector3.One;
            changed = true;
        }
        return Shape;
    }

    private static System.Func<ShapeBuildData?> CaptureHull(IReadOnlyList<float3> hull, BoundingBox? bounds, Vector3 build)
    {
        var points = new float3[hull.Count];
        for (int i = 0; i < points.Length; i++)
            points[i] = hull[i];
        return () =>
        {
            float3[]? built = null;
            if (ConvexHullSolver.Spans(points, points.Length, ToFloat3(build), ThinnestSolid))
            {
                built = new float3[points.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    built[i] = new float3(p.x * build.X, p.y * build.Y, p.z * build.Z);
                }
            }
            else if (bounds is { } box)
            {
                built = ThinCorners(box.Min, box.Max, build);
            }
            if (built == null)
                return null;
            return new ShapeBuildData
            {
                Kind = ShapeBuildKind.Hull,
                Points = built,
                Count = built.Length,
                Extra = new Built(ShapeBuildKind.Hull, null, null, build),
            };
        };
    }
}
