// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Physics;

// cuts a mesh into convex parts on plain arrays, never touches the data model so it runs on any thread
// the mesh is filled into a voxel grid. the part whose hull holds the most room that isnt its own gets cut in two
// along an axis plane, picked for the least hull room left in the pieces it really leaves and for halves of a like
// size, until every part is under the detail asked for or the hull budget is spent. past the budget the cheapest
// neighbours merge. the voxels only steer the cuts, the hull points come from the mesh surface clipped to the cells
// - xlinka
public sealed class ConvexDecomposer
{
    private const byte Open = 0, Shell = 1, Outside = 2, Solid = 3;
    // cut positions tried per axis before the best one is looked at cell by cell
    private const int CoarseCuts = 8;
    // a part this small in cells is never cut again
    private const int SmallestCut = 8;
    // nearest neighbours a part may merge with past the budget
    private const int MergeNeighbours = 6;
    // how much a lopsided cut costs, as a share of the part, so shaving thin slices off a round part never wins
    private const double Balance = 0.1;
    // times pieces may join up again to free hulls for more cuts
    private const int Rounds = 4;
    // share of the allowed room two pieces may add between them to join up again
    private const double Rejoins = 0.25;
    // cell units. a triangle on a cell face belongs to both cells, a point this near a face is on it
    private const float Margin = 1e-4f;
    private const float OnFace = 1e-3f;
    private const int MaxSide = 1024;
    private const long MaxCells = 8L << 20;

    private readonly ConvexSplitSettings _settings;
    private readonly ConvexSplitProgress? _progress;
    private readonly CancellationToken _cancel;
    private readonly ParallelOptions _parallel;

    private int _nx, _ny, _nz, _nxy;
    private int[] _around = Array.Empty<int>();
    private float3 _origin;
    private float _cell;
    private byte[] _grid = Array.Empty<byte>();
    private int[] _owner = Array.Empty<int>();
    // surface points clipped to each shell cell, in cell units, thinned per ninth of the cell and per ninth of each face
    private int[] _sampleCells = Array.Empty<int>();
    private int[] _sampleStart = Array.Empty<int>();
    private float3[] _samples = Array.Empty<float3>();
    private int _nextId;

    private sealed class Part
    {
        public int Id;
        public int[] Cells = Array.Empty<int>();
        public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        // hull of the cells corners, in cell units
        public float3[] Hull = Array.Empty<float3>();
        public double HullVolume;
        // cells whose middle sits inside the hull of this parts cell middles and arent this part
        public double Room;
        public bool Alive = true;
        public int Version;

        public int Span(int axis) => axis == 0 ? MaxX - MinX + 1 : axis == 1 ? MaxY - MinY + 1 : MaxZ - MinZ + 1;
        public int Low(int axis) => axis == 0 ? MinX : axis == 1 ? MinY : MinZ;
    }

    private ConvexDecomposer(ConvexSplitSettings settings, ConvexSplitProgress? progress, CancellationToken cancel)
    {
        _settings = settings;
        _progress = progress;
        _cancel = cancel;
        // half the machine at most, the game keeps drawing frames while a split runs
        _parallel = new ParallelOptions
        {
            MaxDegreeOfParallelism = System.Math.Clamp(Environment.ProcessorCount / 2, 1, 8),
            CancellationToken = cancel,
        };
    }

    // hull points per part in the mesh's own space
    public static List<float3[]> Decompose(float3[] positions, int[] indices, ConvexSplitSettings settings,
        ConvexSplitProgress? progress, CancellationToken cancel)
        => new ConvexDecomposer(settings, progress, cancel).Run(positions, indices);

    private List<float3[]> Run(float3[] positions, int[] indices)
    {
        var hulls = new List<float3[]>();
        if (!MakeGrid(positions, indices))
            return hulls;
        Report(0.02f);
        Rasterise(positions, indices);
        _cancel.ThrowIfCancellationRequested();
        FillOutside();
        Report(0.3f);

        long total = 0;
        foreach (byte state in _grid)
        {
            if (Filled(state))
                total++;
        }
        var islands = Islands();
        if (islands.Count == 0)
            return hulls;

        int budget = System.Math.Clamp(_settings.MaxHulls, 1, 256);
        double allowed = System.Math.Max(_settings.MaxConcavity, 0f) * total;
        var done = Split(islands, allowed, budget);
        // a cut early on can go straight through something already convex, the bottom of a cup cut in four. pieces
        // that join up again with next to no room come back together and the hulls saved go to the worst parts
        for (int round = 0; round < Rounds && done.Count >= budget; round++)
        {
            if (!done.Exists(part => part.Room > allowed && part.Cells.Length >= SmallestCut) || Rejoin(done, allowed) == 0)
                break;
            done = Split(done, allowed, budget);
        }
        Report(0.88f);
        done = Merge(done, budget);
        Report(0.92f);

        var finished = new float3[done.Count][];
        Parallel.For(0, done.Count, _parallel, i => finished[i] = SurfacePoints(done[i]));
        foreach (var points in finished)
        {
            if (points.Length >= 4)
                hulls.Add(points);
        }
        Report(1f);
        return hulls;
    }

    private void Report(float fraction) => _progress?.Report(fraction);

    private bool MakeGrid(float3[] positions, int[] indices)
    {
        var min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new float3(float.MinValue, float.MinValue, float.MinValue);
        bool any = false;
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                int index = indices[i + k];
                if ((uint)index >= (uint)positions.Length)
                    continue;
                var p = positions[index];
                if (!Finite(p))
                    continue;
                min = new float3(MathF.Min(min.x, p.x), MathF.Min(min.y, p.y), MathF.Min(min.z, p.z));
                max = new float3(MathF.Max(max.x, p.x), MathF.Max(max.y, p.y), MathF.Max(max.z, p.z));
                any = true;
            }
        }
        if (!any)
            return false;
        var size = max - min;
        float extent = MathF.Max(size.x, MathF.Max(size.y, size.z));
        if (!(extent > 1e-9f) || !float.IsFinite(extent))
            return false;

        // a flat or thin mesh still gets cells across its thin side
        float floor = extent * 0.02f;
        double box = (double)MathF.Max(size.x, floor) * MathF.Max(size.y, floor) * MathF.Max(size.z, floor);
        int resolution = System.Math.Clamp(_settings.Resolution, 1000, 4_000_000);
        _cell = MathF.Max((float)System.Math.Cbrt(box / resolution), extent / (MaxSide - 4));
        while (true)
        {
            _nx = (int)MathF.Ceiling(size.x / _cell) + 3;
            _ny = (int)MathF.Ceiling(size.y / _cell) + 3;
            _nz = (int)MathF.Ceiling(size.z / _cell) + 3;
            if ((long)_nx * _ny * _nz <= MaxCells)
                break;
            _cell *= 1.1f;
        }
        _nxy = _nx * _ny;
        // one empty cell all round so the outside is one connected region
        _origin = min - new float3(_cell, _cell, _cell);
        int count = _nxy * _nz;
        _grid = new byte[count];
        _owner = new int[count];
        Array.Fill(_owner, -1);

        // filled cells never sit on the grid's edge, their 26 neighbours are always in it
        var around = new List<int>(26);
        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx != 0 || dy != 0 || dz != 0)
                        around.Add(dx + dy * _nx + dz * _nxy);
                }
        _around = around.ToArray();
        return true;
    }

    private int Index(int x, int y, int z) => x + y * _nx + z * _nxy;

    private void Coords(int index, out int x, out int y, out int z)
    {
        z = index / _nxy;
        int rest = index - z * _nxy;
        y = rest / _nx;
        x = rest - y * _nx;
    }

    private float3 World(in float3 cellUnits) => _origin + cellUnits * _cell;

    private static bool Finite(in float3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);

    private static bool Filled(byte state) => state is Shell or Solid;

    // every cell a triangle touches is shell. the triangle clipped to that cell gives the cells surface points, an
    // exact outline of the surface inside it
    private void Rasterise(float3[] positions, int[] indices)
    {
        var bins = new int[_grid.Length];
        var faceBins = new long[_grid.Length];
        var cells = new List<int>();
        var points = new List<float3>();
        Span<float3> polygon = stackalloc float3[16];
        Span<float3> scratch = stackalloc float3[16];
        float inverse = 1f / _cell;
        int triangles = indices.Length / 3;
        for (int t = 0; t < triangles; t++)
        {
            if ((t & 1023) == 0)
            {
                _cancel.ThrowIfCancellationRequested();
                Report(0.02f + 0.23f * t / triangles);
            }
            int ia = indices[t * 3], ib = indices[t * 3 + 1], ic = indices[t * 3 + 2];
            if ((uint)ia >= (uint)positions.Length || (uint)ib >= (uint)positions.Length || (uint)ic >= (uint)positions.Length)
                continue;
            float3 a = (positions[ia] - _origin) * inverse;
            float3 b = (positions[ib] - _origin) * inverse;
            float3 c = (positions[ic] - _origin) * inverse;
            if (!Finite(a) || !Finite(b) || !Finite(c))
                continue;

            int x0 = Inner((int)MathF.Floor(MathF.Min(a.x, MathF.Min(b.x, c.x)) - Margin), _nx);
            int y0 = Inner((int)MathF.Floor(MathF.Min(a.y, MathF.Min(b.y, c.y)) - Margin), _ny);
            int z0 = Inner((int)MathF.Floor(MathF.Min(a.z, MathF.Min(b.z, c.z)) - Margin), _nz);
            int x1 = Inner((int)MathF.Floor(MathF.Max(a.x, MathF.Max(b.x, c.x)) + Margin), _nx);
            int y1 = Inner((int)MathF.Floor(MathF.Max(a.y, MathF.Max(b.y, c.y)) + Margin), _ny);
            int z1 = Inner((int)MathF.Floor(MathF.Max(a.z, MathF.Max(b.z, c.z)) + Margin), _nz);

            // a triangle well inside one cell needs no test or clip
            if (x0 == x1 && y0 == y1 && z0 == z1)
            {
                int only = Index(x0, y0, z0);
                _grid[only] = Shell;
                AddSample(bins, faceBins, cells, points, only, x0, y0, z0, a);
                AddSample(bins, faceBins, cells, points, only, x0, y0, z0, b);
                AddSample(bins, faceBins, cells, points, only, x0, y0, z0, c);
                continue;
            }

            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var centre = new float3(x + 0.5f, y + 0.5f, z + 0.5f);
                        if (!TouchesCell(a - centre, b - centre, c - centre))
                            continue;
                        int index = Index(x, y, z);
                        _grid[index] = Shell;
                        int count = Clip(a, b, c, x, y, z, polygon, scratch);
                        for (int i = 0; i < count; i++)
                            AddSample(bins, faceBins, cells, points, index, x, y, z, polygon[i]);
                    }
        }

        var cellArray = cells.ToArray();
        var pointArray = points.ToArray();
        Array.Sort(cellArray, pointArray);
        var starts = new List<int>();
        var owners = new List<int>();
        for (int i = 0; i < cellArray.Length; i++)
        {
            if (i == 0 || cellArray[i] != cellArray[i - 1])
            {
                owners.Add(cellArray[i]);
                starts.Add(i);
            }
        }
        starts.Add(cellArray.Length);
        _sampleCells = owners.ToArray();
        _sampleStart = starts.ToArray();
        _samples = pointArray;
    }

    private static int Inner(int value, int count) => System.Math.Clamp(value, 1, count - 2);

    // one point per ninth of the cell, and one per ninth of each face for points lying on a face, so the outline where
    // a cut plane meets the surface keeps points right on the plane
    private static void AddSample(int[] bins, long[] faceBins, List<int> cells, List<float3> points, int index, int x, int y, int z, float3 p)
    {
        float fx = p.x - x, fy = p.y - y, fz = p.z - z;
        int face = MathF.Abs(fx) < OnFace ? 0 : MathF.Abs(fx - 1f) < OnFace ? 1
            : MathF.Abs(fy) < OnFace ? 2 : MathF.Abs(fy - 1f) < OnFace ? 3
            : MathF.Abs(fz) < OnFace ? 4 : MathF.Abs(fz - 1f) < OnFace ? 5 : -1;
        int bx = System.Math.Clamp((int)(fx * 3f), 0, 2);
        int by = System.Math.Clamp((int)(fy * 3f), 0, 2);
        int bz = System.Math.Clamp((int)(fz * 3f), 0, 2);
        if (face >= 0)
        {
            int u = face < 2 ? by : bx, v = face < 4 ? bz : by;
            long bit = 1L << (face * 9 + u * 3 + v);
            if ((faceBins[index] & bit) != 0)
                return;
            faceBins[index] |= bit;
        }
        else
        {
            int bit = 1 << (bx + by * 3 + bz * 9);
            if ((bins[index] & bit) != 0)
                return;
            bins[index] |= bit;
        }
        cells.Add(index);
        points.Add(p);
    }

    // separating axis test of a triangle against the cell around the origin, half size a little over a half so a
    // triangle lying exactly on a cell face marks both cells
    private static bool TouchesCell(float3 a, float3 b, float3 c)
    {
        const float half = 0.5f + Margin;
        if (MathF.Max(a.x, MathF.Max(b.x, c.x)) < -half || MathF.Min(a.x, MathF.Min(b.x, c.x)) > half) return false;
        if (MathF.Max(a.y, MathF.Max(b.y, c.y)) < -half || MathF.Min(a.y, MathF.Min(b.y, c.y)) > half) return false;
        if (MathF.Max(a.z, MathF.Max(b.z, c.z)) < -half || MathF.Min(a.z, MathF.Min(b.z, c.z)) > half) return false;

        float3 e0 = b - a, e1 = c - b, e2 = a - c;
        float3 normal = float3.Cross(e0, e1);
        float reach = half * (MathF.Abs(normal.x) + MathF.Abs(normal.y) + MathF.Abs(normal.z));
        if (MathF.Abs(float3.Dot(normal, a)) > reach)
            return false;

        return NoGap(e0, a, b, c, half) && NoGap(e1, a, b, c, half) && NoGap(e2, a, b, c, half);
    }

    // the three axes from one edge crossed with each cell axis
    private static bool NoGap(float3 edge, float3 a, float3 b, float3 c, float half)
    {
        if (Gap(0f, -edge.z, edge.y, a, b, c, half)) return false;
        if (Gap(edge.z, 0f, -edge.x, a, b, c, half)) return false;
        if (Gap(-edge.y, edge.x, 0f, a, b, c, half)) return false;
        return true;
    }

    private static bool Gap(float ax, float ay, float az, in float3 a, in float3 b, in float3 c, float half)
    {
        float pa = ax * a.x + ay * a.y + az * a.z;
        float pb = ax * b.x + ay * b.y + az * b.z;
        float pc = ax * c.x + ay * c.y + az * c.z;
        float reach = half * (MathF.Abs(ax) + MathF.Abs(ay) + MathF.Abs(az));
        return MathF.Min(pa, MathF.Min(pb, pc)) > reach || MathF.Max(pa, MathF.Max(pb, pc)) < -reach;
    }

    // the triangle cut down to one cell and a hair round it, corners of the piece left inside
    private static int Clip(float3 a, float3 b, float3 c, int x, int y, int z, Span<float3> polygon, Span<float3> scratch)
    {
        polygon[0] = a;
        polygon[1] = b;
        polygon[2] = c;
        int count = 3;
        count = ClipPlane(polygon, count, scratch, 0, x - Margin, true);
        count = ClipPlane(scratch, count, polygon, 0, x + 1 + Margin, false);
        count = ClipPlane(polygon, count, scratch, 1, y - Margin, true);
        count = ClipPlane(scratch, count, polygon, 1, y + 1 + Margin, false);
        count = ClipPlane(polygon, count, scratch, 2, z - Margin, true);
        count = ClipPlane(scratch, count, polygon, 2, z + 1 + Margin, false);
        return count;
    }

    private static int ClipPlane(Span<float3> from, int count, Span<float3> into, int axis, float at, bool keepAbove)
    {
        int written = 0;
        for (int i = 0; i < count && written < into.Length - 1; i++)
        {
            float3 p = from[i], q = from[(i + 1) % count];
            float dp = (Axis(p, axis) - at) * (keepAbove ? 1f : -1f);
            float dq = (Axis(q, axis) - at) * (keepAbove ? 1f : -1f);
            if (dp >= 0f)
                into[written++] = p;
            if ((dp >= 0f) != (dq >= 0f))
            {
                float t = dp / (dp - dq);
                into[written++] = p + (q - p) * t;
            }
        }
        return written;
    }

    private static float Axis(in float3 p, int axis) => axis == 0 ? p.x : axis == 1 ? p.y : p.z;

    // flood the empty cells from the corner, whatever the flood cant reach is inside. a mesh with holes leaks and
    // keeps only its shell, which still splits fine
    private void FillOutside()
    {
        var queue = new Queue<int>();
        _grid[0] = Outside;
        queue.Enqueue(0);
        int steps = 0;
        while (queue.Count > 0)
        {
            if ((++steps & 65535) == 0)
                _cancel.ThrowIfCancellationRequested();
            int index = queue.Dequeue();
            Coords(index, out int x, out int y, out int z);
            if (x > 0) Flood(index - 1, queue);
            if (x < _nx - 1) Flood(index + 1, queue);
            if (y > 0) Flood(index - _nx, queue);
            if (y < _ny - 1) Flood(index + _nx, queue);
            if (z > 0) Flood(index - _nxy, queue);
            if (z < _nz - 1) Flood(index + _nxy, queue);
        }
        for (int i = 0; i < _grid.Length; i++)
        {
            if (_grid[i] == Open)
                _grid[i] = Solid;
        }
    }

    private void Flood(int index, Queue<int> queue)
    {
        if (_grid[index] != Open)
            return;
        _grid[index] = Outside;
        queue.Enqueue(index);
    }

    private List<Part> Islands()
    {
        var islands = new List<Part>();
        var cells = new List<int>();
        var stack = new Stack<int>();
        for (int i = 0; i < _grid.Length; i++)
        {
            if (!Filled(_grid[i]) || _owner[i] != -1)
                continue;
            Gather(i, -1, -2, cells, stack);
            islands.Add(NewPart(cells));
        }
        _cancel.ThrowIfCancellationRequested();
        Parallel.For(0, islands.Count, _parallel, i => Measure(islands[i]));
        return islands;
    }

    // every filled cell marked from that touches the seed through faces, edges or corners, relabelled to
    private void Gather(int seed, int from, int to, List<int> cells, Stack<int> stack)
    {
        cells.Clear();
        _owner[seed] = to;
        stack.Push(seed);
        while (stack.Count > 0)
        {
            int index = stack.Pop();
            cells.Add(index);
            foreach (int step in _around)
            {
                int next = index + step;
                if (_owner[next] != from || !Filled(_grid[next]))
                    continue;
                _owner[next] = to;
                stack.Push(next);
            }
        }
    }

    private Part NewPart(List<int> cells)
    {
        var part = new Part { Id = _nextId++, Cells = cells.ToArray() };
        part.MinX = part.MinY = part.MinZ = int.MaxValue;
        part.MaxX = part.MaxY = part.MaxZ = int.MinValue;
        foreach (int index in part.Cells)
        {
            _owner[index] = part.Id;
            Coords(index, out int x, out int y, out int z);
            part.MinX = System.Math.Min(part.MinX, x); part.MaxX = System.Math.Max(part.MaxX, x);
            part.MinY = System.Math.Min(part.MinY, y); part.MaxY = System.Math.Max(part.MaxY, y);
            part.MinZ = System.Math.Min(part.MinZ, z); part.MaxZ = System.Math.Max(part.MaxZ, z);
        }
        return part;
    }

    // first and last cell along X of every row of cells, all a hull of a cell set needs
    private void Rows(int[] cells, int minY, int minZ, int spanY, int spanZ, int[] first, int[] last)
    {
        Array.Fill(first, int.MaxValue, 0, spanY * spanZ);
        Array.Fill(last, int.MinValue, 0, spanY * spanZ);
        foreach (int index in cells)
        {
            Coords(index, out int x, out int y, out int z);
            int row = (y - minY) + (z - minZ) * spanY;
            if (x < first[row]) first[row] = x;
            if (x > last[row]) last[row] = x;
        }
    }

    // hull of the parts cell corners, and the room in the hull of its cell middles that isnt the part. a convex part
    // leaves no room. counting middles keeps the staircase along a sloped face out of it
    private void Measure(Part part)
    {
        int spanY = part.Span(1), spanZ = part.Span(2);
        var first = new int[spanY * spanZ];
        var last = new int[spanY * spanZ];
        Rows(part.Cells, part.MinY, part.MinZ, spanY, spanZ, first, last);
        var corners = new List<float3>();
        var middles = new List<float3>();
        for (int z = 0; z < spanZ; z++)
            for (int y = 0; y < spanY; y++)
            {
                int row = y + z * spanY;
                if (first[row] == int.MaxValue)
                    continue;
                float py = part.MinY + y, pz = part.MinZ + z, low = first[row], high = last[row] + 1f;
                corners.Add(new float3(low, py, pz)); corners.Add(new float3(low, py + 1f, pz));
                corners.Add(new float3(low, py, pz + 1f)); corners.Add(new float3(low, py + 1f, pz + 1f));
                corners.Add(new float3(high, py, pz)); corners.Add(new float3(high, py + 1f, pz));
                corners.Add(new float3(high, py, pz + 1f)); corners.Add(new float3(high, py + 1f, pz + 1f));
                middles.Add(new float3(low + 0.5f, py + 0.5f, pz + 0.5f));
                middles.Add(new float3(high - 0.5f, py + 0.5f, pz + 0.5f));
            }
        var hull = new List<float3>();
        var triangles = new List<int>();
        if (ConvexHullSolver.Solve(corners, 0f, hull, triangles) == ConvexHullSolver.Result.Volume)
        {
            part.Hull = hull.ToArray();
            part.HullVolume = Volume(hull, triangles);
        }
        else
        {
            part.Hull = corners.ToArray();
            part.HullVolume = part.Cells.Length;
        }
        part.Room = ConvexHullSolver.Solve(middles, 0f, hull, triangles) == ConvexHullSolver.Result.Volume
            ? RoomIn(part, hull, triangles)
            : 0;
    }

    private double RoomIn(Part part, List<float3> hull, List<int> triangles)
    {
        int faces = triangles.Count / 3;
        var normals = new float3[faces];
        var offsets = new float[faces];
        for (int f = 0; f < faces; f++)
        {
            float3 a = hull[triangles[f * 3]], b = hull[triangles[f * 3 + 1]], c = hull[triangles[f * 3 + 2]];
            var normal = float3.Cross(b - a, c - a);
            float length = normal.Length;
            // a sliver face cuts nothing
            offsets[f] = float.MaxValue;
            if (length < 1e-12f)
                continue;
            normal /= length;
            normals[f] = normal;
            offsets[f] = float3.Dot(normal, a);
        }
        const float Inside = 1e-3f;
        double room = 0;
        for (int z = part.MinZ; z <= part.MaxZ; z++)
            for (int y = part.MinY; y <= part.MaxY; y++)
            {
                float py = y + 0.5f, pz = z + 0.5f;
                float low = float.MinValue, high = float.MaxValue;
                bool empty = false;
                for (int f = 0; f < faces && !empty; f++)
                {
                    var n = normals[f];
                    float rest = offsets[f] - Inside - n.y * py - n.z * pz;
                    if (MathF.Abs(n.x) < 1e-9f)
                        empty = rest <= 0f;
                    else if (n.x > 0f)
                        high = MathF.Min(high, rest / n.x);
                    else
                        low = MathF.Max(low, rest / n.x);
                }
                if (empty || low >= high)
                    continue;
                int from = System.Math.Max((int)MathF.Ceiling(low - 0.5f), part.MinX);
                int to = System.Math.Min((int)MathF.Floor(high - 0.5f), part.MaxX);
                for (int x = from; x <= to; x++)
                {
                    if (_owner[Index(x, y, z)] != part.Id)
                        room++;
                }
            }
        return room;
    }

    private static double Volume(List<float3> hull, List<int> triangles)
    {
        if (hull.Count == 0)
            return 0;
        float3 centre = hull[0];
        double total = 0;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            float3 a = hull[triangles[i]] - centre, b = hull[triangles[i + 1]] - centre, c = hull[triangles[i + 2]] - centre;
            total += (double)a.x * ((double)b.y * c.z - (double)b.z * c.y)
                - (double)a.y * ((double)b.x * c.z - (double)b.z * c.x)
                + (double)a.z * ((double)b.x * c.y - (double)b.y * c.x);
        }
        return System.Math.Abs(total / 6.0);
    }

    // per layer of cells across one axis, the outline of that layer set at both of its faces. the hull of any run of
    // layers is the hull of their outlines, a few points per layer instead of every cell corner
    private sealed class SlabSet
    {
        public float3[][] Lifted = Array.Empty<float3[]>();
        public int[] Counts = Array.Empty<int>();
        public int Total;
    }

    private SlabSet Slabs(Part part, int axis)
    {
        int lowA = part.Low(axis);
        int slabs = part.Span(axis);
        // b and c are the other two axes in order
        int lowB = axis == 0 ? part.MinY : part.MinX;
        int rows = axis == 0 ? part.Span(1) : part.Span(0);
        var first = new int[slabs * rows];
        var last = new int[slabs * rows];
        Array.Fill(first, int.MaxValue);
        Array.Fill(last, int.MinValue);
        var counts = new int[slabs];
        foreach (int index in part.Cells)
        {
            Coords(index, out int x, out int y, out int z);
            int a = axis == 0 ? x : axis == 1 ? y : z;
            int b = axis == 0 ? y : x;
            int c = axis == 2 ? y : z;
            int slot = (a - lowA) * rows + (b - lowB);
            if (c < first[slot]) first[slot] = c;
            if (c > last[slot]) last[slot] = c;
            counts[a - lowA]++;
        }

        var set = new SlabSet { Lifted = new float3[slabs][], Counts = counts, Total = part.Cells.Length };
        var outline = new List<float2>();
        var flat = new List<float2>();
        for (int s = 0; s < slabs; s++)
        {
            flat.Clear();
            for (int r = 0; r < rows; r++)
            {
                int slot = s * rows + r;
                if (first[slot] == int.MaxValue)
                    continue;
                float b = lowB + r;
                flat.Add(new float2(b, first[slot]));
                flat.Add(new float2(b + 1f, first[slot]));
                flat.Add(new float2(b, last[slot] + 1f));
                flat.Add(new float2(b + 1f, last[slot] + 1f));
            }
            Outline(flat, outline);
            var lifted = new float3[outline.Count * 2];
            float near = lowA + s, far = lowA + s + 1;
            for (int i = 0; i < outline.Count; i++)
            {
                lifted[i * 2] = Lift(axis, near, outline[i]);
                lifted[i * 2 + 1] = Lift(axis, far, outline[i]);
            }
            set.Lifted[s] = lifted;
        }
        return set;
    }

    private static float3 Lift(int axis, float a, float2 bc) => axis switch
    {
        0 => new float3(a, bc.x, bc.y),
        1 => new float3(bc.x, a, bc.y),
        _ => new float3(bc.x, bc.y, a),
    };

    // monotone chain, corners only
    private static void Outline(List<float2> points, List<float2> outline)
    {
        outline.Clear();
        if (points.Count <= 2)
        {
            outline.AddRange(points);
            return;
        }
        points.Sort((p, q) => p.x != q.x ? p.x.CompareTo(q.x) : p.y.CompareTo(q.y));
        var chain = new float2[points.Count * 2];
        int k = 0;
        for (int i = 0; i < points.Count; i++)
        {
            while (k >= 2 && Turn(chain[k - 2], chain[k - 1], points[i]) <= 0f)
                k--;
            chain[k++] = points[i];
        }
        for (int i = points.Count - 2, lower = k + 1; i >= 0; i--)
        {
            while (k >= lower && Turn(chain[k - 2], chain[k - 1], points[i]) <= 0f)
                k--;
            chain[k++] = points[i];
        }
        for (int i = 0; i < k - 1; i++)
            outline.Add(chain[i]);
    }

    private static float Turn(float2 o, float2 a, float2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

    private List<Part> Split(List<Part> parts, double allowed, int budget)
    {
        var done = new List<Part>();
        var queue = new PriorityQueue<Part, double>();
        foreach (var part in parts)
            Queue(part);
        int count = parts.Count;
        while (queue.Count > 0 && count < budget)
        {
            _cancel.ThrowIfCancellationRequested();
            var part = queue.Dequeue();
            var pieces = Cut(part);
            if (pieces == null)
            {
                done.Add(part);
                continue;
            }
            part.Alive = false;
            count += pieces.Count - 1;
            foreach (var piece in pieces)
                Queue(piece);
            Report(0.3f + 0.58f * System.Math.Min(count / (float)budget, 1f));
        }
        while (queue.Count > 0)
            done.Add(queue.Dequeue());
        return done;

        void Queue(Part part)
        {
            if (part.Room > allowed && part.Cells.Length >= SmallestCut)
                queue.Enqueue(part, -part.Room);
            else
                done.Add(part);
        }
    }

    // the axis planes between cell layers worth a closer look. every few layers on each axis then layer by layer round
    // the best of each, scored on the two sides hulls, plus on each axis the layer where the cross section changes
    // most, a neck or a shoulder. those few are cut for real and scored on the pieces they leave
    private List<Part>? Cut(Part part)
    {
        var sets = new SlabSet?[3];
        var shortlist = new List<(int Axis, int At)>();
        for (int axis = 0; axis < 3; axis++)
        {
            int span = part.Span(axis);
            if (span < 2)
                continue;
            var set = sets[axis] = Slabs(part, axis);
            int step = System.Math.Max(1, (int)MathF.Ceiling((span - 1) / (float)CoarseCuts));
            var tries = new List<int>();
            for (int at = step; at < span; at += step)
                tries.Add(at);
            int best = Best(tries, Costs(set, tries));
            if (best >= 0 && step > 1)
            {
                var near = new List<int> { best };
                for (int at = System.Math.Max(1, best - step + 1); at <= System.Math.Min(span - 1, best + step - 1); at++)
                {
                    if (at != best)
                        near.Add(at);
                }
                best = Best(near, Costs(set, near));
            }
            if (best >= 0)
                shortlist.Add((axis, best));
            int shoulder = Shoulder(set.Counts);
            if (shoulder > 0 && shoulder != best)
                shortlist.Add((axis, shoulder));
        }
        if (shortlist.Count == 0)
            return null;

        List<List<int>>? chosen = null;
        double chosenCost = double.PositiveInfinity;
        foreach (var (axis, at) in shortlist)
        {
            _cancel.ThrowIfCancellationRequested();
            var pieces = TryCut(part, axis, at, out int below);
            if (pieces == null)
                continue;
            double excess = 0;
            foreach (var piece in pieces)
                excess += Excess(piece);
            double cost = (excess + Balance * System.Math.Abs(part.Cells.Length - 2 * below)) / part.Cells.Length;
            if (cost < chosenCost)
            {
                chosenCost = cost;
                chosen = pieces;
            }
        }
        if (chosen == null)
            return null;

        var made = new List<Part>(chosen.Count);
        foreach (var cells in chosen)
            made.Add(NewPart(cells));
        Parallel.For(0, made.Count, _parallel, i => Measure(made[i]));
        return made;
    }

    // the cut between the two layers whose cell counts differ by the largest share, 0 when theyre all alike
    private static int Shoulder(int[] counts)
    {
        int at = 0;
        double widest = 0.25;
        for (int i = 1; i < counts.Length; i++)
        {
            int a = counts[i - 1], b = counts[i];
            if (a == 0 || b == 0)
                continue;
            double change = System.Math.Abs(System.Math.Log(a / (double)b));
            if (change > widest)
            {
                widest = change;
                at = i;
            }
        }
        return at;
    }

    // the cut made for a look, pieces as cell lists. the part keeps its cells, nothing here is final
    private List<List<int>>? TryCut(Part part, int axis, int at, out int below)
    {
        int low = part.Low(axis);
        const int Below = -3, Above = -4, Taken = -5;
        below = 0;
        foreach (int index in part.Cells)
        {
            Coords(index, out int x, out int y, out int z);
            int a = axis == 0 ? x : axis == 1 ? y : z;
            bool under = a - low < at;
            _owner[index] = under ? Below : Above;
            if (under)
                below++;
        }
        List<List<int>>? pieces = null;
        if (below > 0 && below < part.Cells.Length)
        {
            pieces = new List<List<int>>();
            var stack = new Stack<int>();
            foreach (int seed in part.Cells)
            {
                int side = _owner[seed];
                if (side != Below && side != Above)
                    continue;
                var cells = new List<int>();
                Gather(seed, side, Taken, cells, stack);
                pieces.Add(cells);
            }
        }
        foreach (int index in part.Cells)
            _owner[index] = part.Id;
        return pieces;
    }

    // corner hull volume less the cells of a cell list
    private double Excess(List<int> cells)
    {
        int minY = int.MaxValue, minZ = int.MaxValue, maxY = int.MinValue, maxZ = int.MinValue;
        foreach (int index in cells)
        {
            Coords(index, out _, out int y, out int z);
            minY = System.Math.Min(minY, y); maxY = System.Math.Max(maxY, y);
            minZ = System.Math.Min(minZ, z); maxZ = System.Math.Max(maxZ, z);
        }
        int spanY = maxY - minY + 1, spanZ = maxZ - minZ + 1;
        var first = new int[spanY * spanZ];
        var last = new int[spanY * spanZ];
        Rows(cells.ToArray(), minY, minZ, spanY, spanZ, first, last);
        var corners = new List<float3>();
        for (int z = 0; z < spanZ; z++)
            for (int y = 0; y < spanY; y++)
            {
                int row = y + z * spanY;
                if (first[row] == int.MaxValue)
                    continue;
                float py = minY + y, pz = minZ + z, low = first[row], high = last[row] + 1f;
                corners.Add(new float3(low, py, pz)); corners.Add(new float3(low, py + 1f, pz));
                corners.Add(new float3(low, py, pz + 1f)); corners.Add(new float3(low, py + 1f, pz + 1f));
                corners.Add(new float3(high, py, pz)); corners.Add(new float3(high, py + 1f, pz));
                corners.Add(new float3(high, py, pz + 1f)); corners.Add(new float3(high, py + 1f, pz + 1f));
            }
        var hull = new List<float3>();
        var triangles = new List<int>();
        double volume = ConvexHullSolver.Solve(corners, 0f, hull, triangles) == ConvexHullSolver.Result.Volume
            ? Volume(hull, triangles)
            : cells.Count;
        return System.Math.Max(volume - cells.Count, 0);
    }

    // side hull room plus the lopsidedness, per cut position, without looking at pieces
    private double[] Costs(SlabSet set, List<int> tries)
    {
        var costs = new double[tries.Count];
        Parallel.For(0, tries.Count, _parallel, () => (new List<float3>(), new List<float3>(), new List<int>()), (i, _, buffers) =>
        {
            int at = tries[i];
            int below = 0;
            for (int s = 0; s < at; s++)
                below += set.Counts[s];
            if (below == 0 || below == set.Total)
            {
                costs[i] = double.PositiveInfinity;
                return buffers;
            }
            double hulls = HullOf(set, 0, at, buffers) + HullOf(set, at, set.Lifted.Length, buffers);
            costs[i] = (hulls - set.Total + Balance * System.Math.Abs(set.Total - 2 * below)) / set.Total;
            return buffers;
        }, _ => { });
        return costs;
    }

    private static double HullOf(SlabSet set, int from, int to, (List<float3> Points, List<float3> Hull, List<int> Triangles) buffers)
    {
        var points = buffers.Points;
        points.Clear();
        for (int s = from; s < to; s++)
            points.AddRange(set.Lifted[s]);
        return ConvexHullSolver.Solve(points, 0f, buffers.Hull, buffers.Triangles) == ConvexHullSolver.Result.Volume
            ? Volume(buffers.Hull, buffers.Triangles)
            : 0;
    }

    // position with the lowest cost, the earliest on a tie so a run gives the same parts every time. -1 for none
    private static int Best(List<int> tries, double[] costs)
    {
        int best = -1;
        for (int i = 0; i < costs.Length; i++)
        {
            if (double.IsFinite(costs[i]) && (best < 0 || costs[i] < costs[best]))
                best = i;
        }
        return best < 0 ? -1 : tries[best];
    }

    // pieces that touch and whose joint hull adds at most a quarter of the allowed room join up again, as long as the
    // joined part needs no cut itself. the cheapest pairs first. how many joined
    private int Rejoin(List<Part> parts, double allowed)
    {
        int joined = 0;
        var hull = new List<float3>();
        var triangles = new List<int>();
        var points = new List<float3>();
        var refused = new HashSet<(int, int)>();
        while (true)
        {
            _cancel.ThrowIfCancellationRequested();
            Part? bestA = null, bestB = null;
            double bestCost = double.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                {
                    Part a = parts[i], b = parts[j];
                    if (a.Room > allowed || b.Room > allowed || Gap(a, b) > 1f || refused.Contains((a.Id, b.Id)))
                        continue;
                    points.Clear();
                    points.AddRange(a.Hull);
                    points.AddRange(b.Hull);
                    if (ConvexHullSolver.Solve(points, 0f, hull, triangles) != ConvexHullSolver.Result.Volume)
                        continue;
                    double cost = Volume(hull, triangles) - a.HullVolume - b.HullVolume;
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestA = a;
                        bestB = b;
                    }
                }
            if (bestA == null || bestB == null || bestCost > allowed * Rejoins)
                return joined;

            var cells = new List<int>(bestA.Cells.Length + bestB.Cells.Length);
            cells.AddRange(bestA.Cells);
            cells.AddRange(bestB.Cells);
            var whole = NewPart(cells);
            Measure(whole);
            if (whole.Room > allowed)
            {
                foreach (int index in bestA.Cells)
                    _owner[index] = bestA.Id;
                foreach (int index in bestB.Cells)
                    _owner[index] = bestB.Id;
                refused.Add((bestA.Id, bestB.Id));
                continue;
            }
            bestA.Alive = bestB.Alive = false;
            parts.Remove(bestA);
            parts.Remove(bestB);
            parts.Add(whole);
            joined++;
        }
    }

    // past the budget the pair whose joint hull adds the least room merges first, looking only at near neighbours
    private List<Part> Merge(List<Part> parts, int budget)
    {
        if (parts.Count <= budget)
            return parts;
        var alive = new List<Part>(parts);
        var queue = new PriorityQueue<(Part A, Part B, int VersionA, int VersionB), double>();
        foreach (var part in alive)
            PairUp(part, alive, queue);
        int count = alive.Count;
        var hull = new List<float3>();
        var triangles = new List<int>();
        var points = new List<float3>();
        while (count > budget)
        {
            _cancel.ThrowIfCancellationRequested();
            // every pair a part had can go stale while its neighbours merge, pair the rest up again
            if (queue.Count == 0)
            {
                foreach (var part in alive)
                    PairUp(part, alive, queue);
                if (queue.Count == 0)
                    break;
            }
            var (a, b, versionA, versionB) = queue.Dequeue();
            if (!a.Alive || !b.Alive || a.Version != versionA || b.Version != versionB)
                continue;

            var cells = new int[a.Cells.Length + b.Cells.Length];
            a.Cells.CopyTo(cells, 0);
            b.Cells.CopyTo(cells, a.Cells.Length);
            foreach (int index in b.Cells)
                _owner[index] = a.Id;
            a.Cells = cells;
            a.MinX = System.Math.Min(a.MinX, b.MinX); a.MaxX = System.Math.Max(a.MaxX, b.MaxX);
            a.MinY = System.Math.Min(a.MinY, b.MinY); a.MaxY = System.Math.Max(a.MaxY, b.MaxY);
            a.MinZ = System.Math.Min(a.MinZ, b.MinZ); a.MaxZ = System.Math.Max(a.MaxZ, b.MaxZ);
            points.Clear();
            points.AddRange(a.Hull);
            points.AddRange(b.Hull);
            if (ConvexHullSolver.Solve(points, 0f, hull, triangles) == ConvexHullSolver.Result.Volume)
            {
                a.Hull = hull.ToArray();
                a.HullVolume = Volume(hull, triangles);
            }
            else
            {
                a.Hull = points.ToArray();
            }
            a.Version++;
            b.Alive = false;
            alive.Remove(b);
            count--;
            PairUp(a, alive, queue);
            Report(0.88f + 0.04f * (1f - (count - budget) / (float)System.Math.Max(parts.Count - budget, 1)));
        }
        return alive;
    }

    private static void PairUp(Part part, List<Part> alive, PriorityQueue<(Part, Part, int, int), double> queue)
    {
        var nearest = new List<(float Gap, Part Other)>();
        foreach (var other in alive)
        {
            if (!ReferenceEquals(other, part))
                nearest.Add((Gap(part, other), other));
        }
        nearest.Sort((p, q) => p.Gap != q.Gap ? p.Gap.CompareTo(q.Gap) : p.Other.Id.CompareTo(q.Other.Id));
        var points = new List<float3>();
        var hull = new List<float3>();
        var triangles = new List<int>();
        for (int i = 0; i < nearest.Count && i < MergeNeighbours; i++)
        {
            var other = nearest[i].Other;
            points.Clear();
            points.AddRange(part.Hull);
            points.AddRange(other.Hull);
            double joint = ConvexHullSolver.Solve(points, 0f, hull, triangles) == ConvexHullSolver.Result.Volume
                ? Volume(hull, triangles)
                : part.HullVolume + other.HullVolume;
            queue.Enqueue((part, other, part.Version, other.Version), joint - part.HullVolume - other.HullVolume);
        }
    }

    private static float Gap(Part a, Part b)
    {
        float dx = System.Math.Max(0, System.Math.Max(a.MinX - b.MaxX, b.MinX - a.MaxX));
        float dy = System.Math.Max(0, System.Math.Max(a.MinY - b.MaxY, b.MinY - a.MaxY));
        float dz = System.Math.Max(0, System.Math.Max(a.MinZ - b.MaxZ, b.MinZ - a.MaxZ));
        return dx * dx + dy * dy + dz * dz;
    }

    // the mesh surface inside the parts cells, plus the corners of every face it shares with another part across a
    // cut. hull vertices in the meshs space
    private float3[] SurfacePoints(Part part)
    {
        var points = new List<float3>();
        foreach (int index in part.Cells)
        {
            if (_grid[index] == Shell)
            {
                int at = Array.BinarySearch(_sampleCells, index);
                if (at >= 0)
                {
                    for (int i = _sampleStart[at]; i < _sampleStart[at + 1]; i++)
                        points.Add(World(_samples[i]));
                }
                continue;
            }
            Coords(index, out int x, out int y, out int z);
            CutFace(part, index - 1, x, y, z, 0, false, points);
            CutFace(part, index + 1, x, y, z, 0, true, points);
            CutFace(part, index - _nx, x, y, z, 1, false, points);
            CutFace(part, index + _nx, x, y, z, 1, true, points);
            CutFace(part, index - _nxy, x, y, z, 2, false, points);
            CutFace(part, index + _nxy, x, y, z, 2, true, points);
        }
        var hull = new List<float3>();
        var triangles = new List<int>();
        if (ConvexHullSolver.Solve(points, 0f, hull, triangles) != ConvexHullSolver.Result.Volume)
            return points.ToArray();
        // the solver can still leave points out past a near flat side, those go back in with the corners it kept
        float tolerance = _cell * 0.01f;
        for (int round = 0; round < 3; round++)
        {
            var missed = Missed(points, hull, triangles, tolerance);
            if (missed.Count == 0)
                break;
            missed.AddRange(hull);
            if (ConvexHullSolver.Solve(missed, 0f, hull, triangles) != ConvexHullSolver.Result.Volume)
                return points.ToArray();
        }
        return hull.ToArray();
    }

    // points further out than the tolerance past any face
    private static List<float3> Missed(List<float3> points, List<float3> hull, List<int> triangles, float tolerance)
    {
        int faces = triangles.Count / 3;
        var planes = new double[faces * 4];
        int count = 0;
        for (int f = 0; f < faces; f++)
        {
            float3 a = hull[triangles[f * 3]], b = hull[triangles[f * 3 + 1]], c = hull[triangles[f * 3 + 2]];
            double ux = (double)b.x - a.x, uy = (double)b.y - a.y, uz = (double)b.z - a.z;
            double vx = (double)c.x - a.x, vy = (double)c.y - a.y, vz = (double)c.z - a.z;
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double length = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length <= 0)
                continue;
            planes[count * 4] = nx / length;
            planes[count * 4 + 1] = ny / length;
            planes[count * 4 + 2] = nz / length;
            planes[count * 4 + 3] = (nx * a.x + ny * a.y + nz * a.z) / length;
            count++;
        }
        var missed = new List<float3>();
        foreach (var p in points)
        {
            for (int f = 0; f < count; f++)
            {
                if (planes[f * 4] * p.x + planes[f * 4 + 1] * p.y + planes[f * 4 + 2] * p.z - planes[f * 4 + 3] > tolerance)
                {
                    missed.Add(p);
                    break;
                }
            }
        }
        return missed;
    }

    private void CutFace(Part part, int neighbour, int x, int y, int z, int axis, bool upper, List<float3> points)
    {
        if (!Filled(_grid[neighbour]) || _owner[neighbour] == part.Id)
            return;
        float at = (axis == 0 ? x : axis == 1 ? y : z) + (upper ? 1f : 0f);
        float u = axis == 0 ? y : x;
        float v = axis == 2 ? y : z;
        points.Add(World(Lift(axis, at, new float2(u, v))));
        points.Add(World(Lift(axis, at, new float2(u + 1f, v))));
        points.Add(World(Lift(axis, at, new float2(u, v + 1f))));
        points.Add(World(Lift(axis, at, new float2(u + 1f, v + 1f))));
    }
}
