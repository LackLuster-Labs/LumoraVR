// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

// Constrained Delaunay triangulation over existing corners: first ring is the outline, later rings are holes. Rings with fewer than three points or negligible area are omitted; an invalid outline yields no triangles. - xlinka
// Output is counterclockwise regardless of input winding. Outline and hole edges never flip; self-intersections are not repaired and may produce an overlapping surface. - xlinka
public sealed class PhosPolygonTriangulation
{
    private float2[] _input = Array.Empty<float2>();
    private int[] _vertex = Array.Empty<int>();
    private int _count;
    private readonly List<int> _ringStart = new();

    // normalised copy, predicates run in doubles on a unit box so the flip tolerance means the same at any size
    private double[] _x = Array.Empty<double>();
    private double[] _y = Array.Empty<double>();

    // ring corners as a linked list, bridges add two nodes a hole
    private int[] _slot = Array.Empty<int>();
    private int[] _next = Array.Empty<int>();
    private int[] _prev = Array.Empty<int>();
    private int _nodes;

    private int[] _tri = Array.Empty<int>();
    private int _triangles;

    private readonly Dictionary<long, int> _halfEdges = new();
    private readonly HashSet<long> _fixed = new();
    private readonly List<int> _stack = new();
    private readonly List<(int Ring, double MaxX)> _holes = new();

    public int PointCount => _count;

    public void Clear()
    {
        _count = 0;
        _ringStart.Clear();
    }

    public void BeginRing() => _ringStart.Add(_count);

    public void Add(float2 point, int vertex)
    {
        if (_ringStart.Count == 0)
            _ringStart.Add(0);
        if (_count == _input.Length)
        {
            int size = System.Math.Max(16, _input.Length * 2);
            Array.Resize(ref _input, size);
            Array.Resize(ref _vertex, size);
        }
        _input[_count] = point;
        _vertex[_count] = vertex;
        _count++;
    }

    private int RingCount(int ring) => (ring + 1 < _ringStart.Count ? _ringStart[ring + 1] : _count) - _ringStart[ring];

    // appends three vertex indices a triangle, returns how many triangles it added
    public int Triangulate(List<int> output)
    {
        _triangles = 0;
        if (_ringStart.Count == 0 || RingCount(0) < 3)
            return 0;
        Normalise();

        int outline = RingCount(0);
        double area = Area(_ringStart[0], outline);
        if (!(System.Math.Abs(area) > 1e-14))
            return 0;
        if (area < 0)
            Reverse(_ringStart[0], outline);

        EnsureNodes(_count + 2 * _ringStart.Count);
        _nodes = 0;
        int head = LinkRing(_ringStart[0], outline);

        _holes.Clear();
        for (int ring = 1; ring < _ringStart.Count; ring++)
        {
            int count = RingCount(ring);
            if (count < 3)
                continue;
            int start = _ringStart[ring];
            double holeArea = Area(start, count);
            if (!(System.Math.Abs(holeArea) > 1e-14))
                continue;
            // holes wind against the outline so the bridged ring stays one counter-clockwise walk
            if (holeArea > 0)
                Reverse(start, count);
            double maxX = double.MinValue;
            for (int i = 0; i < count; i++)
                maxX = System.Math.Max(maxX, _x[start + i]);
            _holes.Add((ring, maxX));
        }
        // rightmost first, a later hole can bridge to one already joined
        _holes.Sort((a, b) => b.MaxX.CompareTo(a.MaxX));
        foreach (var (ring, _) in _holes)
        {
            int hole = LinkRing(_ringStart[ring], RingCount(ring));
            head = Bridge(head, hole);
        }

        EnsureTriangles(_nodes);
        ClipEars(head);
        MarkFixedEdges();
        Flip();

        for (int t = 0; t < _triangles; t++)
        {
            output.Add(_vertex[_tri[t * 3]]);
            output.Add(_vertex[_tri[t * 3 + 1]]);
            output.Add(_vertex[_tri[t * 3 + 2]]);
        }
        return _triangles;
    }

    private void Normalise()
    {
        if (_x.Length < _count)
        {
            _x = new double[_input.Length];
            _y = new double[_input.Length];
        }
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int i = 0; i < _count; i++)
        {
            minX = System.Math.Min(minX, _input[i].x);
            minY = System.Math.Min(minY, _input[i].y);
            maxX = System.Math.Max(maxX, _input[i].x);
            maxY = System.Math.Max(maxY, _input[i].y);
        }
        double extent = System.Math.Max(maxX - minX, maxY - minY);
        double scale = extent > 0 && double.IsFinite(extent) ? 1.0 / extent : 1.0;
        for (int i = 0; i < _count; i++)
        {
            _x[i] = (_input[i].x - minX) * scale;
            _y[i] = (_input[i].y - minY) * scale;
        }
    }

    private double Area(int start, int count)
    {
        double sum = 0;
        for (int i = 0, j = count - 1; i < count; j = i++)
            sum += (_x[start + j] - _x[start + i]) * (_y[start + j] + _y[start + i]);
        return sum * 0.5;
    }

    private void Reverse(int start, int count)
    {
        for (int i = 0, j = count - 1; i < j; i++, j--)
        {
            (_input[start + i], _input[start + j]) = (_input[start + j], _input[start + i]);
            (_vertex[start + i], _vertex[start + j]) = (_vertex[start + j], _vertex[start + i]);
            (_x[start + i], _x[start + j]) = (_x[start + j], _x[start + i]);
            (_y[start + i], _y[start + j]) = (_y[start + j], _y[start + i]);
        }
    }

    private void EnsureNodes(int size)
    {
        if (_slot.Length >= size)
            return;
        size = System.Math.Max(size, _slot.Length * 2);
        _slot = new int[size];
        _next = new int[size];
        _prev = new int[size];
    }

    private void EnsureTriangles(int nodes)
    {
        if (_tri.Length < nodes * 3)
            _tri = new int[System.Math.Max(nodes * 3, _tri.Length * 2)];
    }

    private int LinkRing(int start, int count)
    {
        int first = _nodes;
        for (int i = 0; i < count; i++)
        {
            int node = _nodes++;
            _slot[node] = start + i;
            _next[node] = i == count - 1 ? first : node + 1;
            _prev[node] = i == 0 ? first + count - 1 : node - 1;
        }
        return first;
    }

    private double X(int node) => _x[_slot[node]];
    private double Y(int node) => _y[_slot[node]];

    // > 0 when p, q, r turn left
    private double Cross(int p, int q, int r)
        => (X(q) - X(p)) * (Y(r) - Y(p)) - (Y(q) - Y(p)) * (X(r) - X(p));

    private static double Cross(double px, double py, double qx, double qy, double rx, double ry)
        => (qx - px) * (ry - py) - (qy - py) * (rx - px);

    private bool SamePlace(int a, int b) => X(a) == X(b) && Y(a) == Y(b);

    // HOLES

    // ray from the holes rightmost corner to +x, the outline edge it meets first gives a corner it can see, or a
    // corner poking into that view closer to the ray (the bridge rule for polygons with holes)
    private int Bridge(int outer, int hole)
    {
        int m = hole;
        for (int node = _next[hole]; node != hole; node = _next[node])
        {
            if (X(node) > X(m) || (X(node) == X(m) && Y(node) < Y(m)))
                m = node;
        }
        double mx = X(m), my = Y(m);

        int edge = -1;
        double hitX = double.MaxValue;
        int node0 = outer;
        do
        {
            int a = node0, b = _next[node0];
            double ay = Y(a), by = Y(b);
            if ((ay <= my && by >= my || ay >= my && by <= my) && ay != by)
            {
                double x = X(a) + (my - ay) * (X(b) - X(a)) / (by - ay);
                if (x >= mx && x < hitX)
                {
                    hitX = x;
                    edge = a;
                }
            }
            else if (ay == my && by == my)
            {
                double x = System.Math.Min(X(a), X(b));
                if (x >= mx && x < hitX)
                {
                    hitX = System.Math.Max(x, mx);
                    edge = a;
                }
            }
            node0 = _next[node0];
        } while (node0 != outer);

        int target;
        if (edge < 0)
        {
            target = Nearest(outer, mx, my);
        }
        else
        {
            int a = edge, b = _next[edge];
            target = X(a) > X(b) ? a : b;
            if (hitX == X(a) && my == Y(a))
                target = a;
            else if (hitX == X(b) && my == Y(b))
                target = b;
            else
            {
                double px = X(target), py = Y(target);
                double best = double.MaxValue, bestDistance = double.MaxValue;
                int node = outer;
                do
                {
                    if (node != target && !SamePlace(node, target) && X(node) >= mx
                        && Inside(mx, my, hitX, my, px, py, X(node), Y(node)))
                    {
                        double dx = X(node) - mx, dy = System.Math.Abs(Y(node) - my);
                        double slope = dx > 0 ? dy / dx : double.MaxValue;
                        double distance = dx * dx + dy * dy;
                        if (slope < best || (slope == best && distance < bestDistance))
                        {
                            best = slope;
                            bestDistance = distance;
                            target = node;
                        }
                    }
                    node = _next[node];
                } while (node != outer);
            }
        }

        // a corner already used by a bridge has twins in the same place, take the one whose corner opens towards
        // the hole
        int pick = target;
        int scan = outer;
        do
        {
            if (SamePlace(scan, target) && LocallyInside(scan, m))
            {
                pick = scan;
                break;
            }
            scan = _next[scan];
        } while (scan != outer);

        Splice(pick, m);
        return outer;
    }

    private int Nearest(int outer, double x, double y)
    {
        int best = outer;
        double bestDistance = double.MaxValue;
        int node = outer;
        do
        {
            double dx = X(node) - x, dy = Y(node) - y;
            double distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = node;
            }
            node = _next[node];
        } while (node != outer);
        return best;
    }

    // the direction to target falls inside the corner at node, outline counter-clockwise
    private bool LocallyInside(int node, int target)
    {
        int prev = _prev[node], next = _next[node];
        double nx = X(node), ny = Y(node), tx = X(target), ty = Y(target);
        bool towardsNext = Cross(nx, ny, X(next), Y(next), tx, ty) >= 0;
        bool beforePrev = Cross(nx, ny, tx, ty, X(prev), Y(prev)) >= 0;
        return Cross(prev, node, next) >= 0 ? towardsNext && beforePrev : towardsNext || beforePrev;
    }

    // v -> m -> rest of the hole -> m' -> v' -> what came after v
    private void Splice(int v, int m)
    {
        int v2 = _nodes++;
        int m2 = _nodes++;
        _slot[v2] = _slot[v];
        _slot[m2] = _slot[m];
        int vNext = _next[v];
        int mPrev = _prev[m];

        _next[v] = m;
        _prev[m] = v;

        _next[mPrev] = m2;
        _prev[m2] = mPrev;

        _next[m2] = v2;
        _prev[v2] = m2;

        _next[v2] = vNext;
        _prev[vNext] = v2;
    }

    // EARS

    private void ClipEars(int start)
    {
        int remaining = 1;
        for (int node = _next[start]; node != start; node = _next[node])
            remaining++;

        int ear = start;
        int stop = ear;
        while (remaining > 3)
        {
            int prev = _prev[ear], next = _next[ear];
            if (IsEar(prev, ear, next))
            {
                Emit(prev, ear, next);
                Unlink(ear);
                remaining--;
                ear = next;
                stop = next;
                continue;
            }
            ear = next;
            if (ear != stop)
                continue;

            // a full lap without an ear, the ring touches or crosses itself. take the fattest left turn anyway,
            // failing that drop a corner with no area, failing that give up
            int forced = -1;
            double fattest = 0;
            int node = ear;
            do
            {
                double turn = Cross(_prev[node], node, _next[node]);
                if (turn > fattest)
                {
                    fattest = turn;
                    forced = node;
                }
                node = _next[node];
            } while (node != ear);
            if (forced >= 0)
            {
                Emit(_prev[forced], forced, _next[forced]);
            }
            else
            {
                node = ear;
                do
                {
                    if (Cross(_prev[node], node, _next[node]) == 0)
                    {
                        forced = node;
                        break;
                    }
                    node = _next[node];
                } while (node != ear);
                if (forced < 0)
                    return;
            }
            ear = _next[forced];
            stop = ear;
            Unlink(forced);
            remaining--;
        }
        int last = ear;
        if (Cross(_prev[last], last, _next[last]) > 0)
            Emit(_prev[last], last, _next[last]);
    }

    private bool IsEar(int a, int b, int c)
    {
        if (Cross(a, b, c) <= 0)
            return false;
        double ax = X(a), ay = Y(a), bx = X(b), by = Y(b), cx = X(c), cy = Y(c);
        double minX = System.Math.Min(ax, System.Math.Min(bx, cx)), maxX = System.Math.Max(ax, System.Math.Max(bx, cx));
        double minY = System.Math.Min(ay, System.Math.Min(by, cy)), maxY = System.Math.Max(ay, System.Math.Max(by, cy));
        for (int p = _next[c]; p != a; p = _next[p])
        {
            double px = X(p), py = Y(p);
            if (px < minX || px > maxX || py < minY || py > maxY)
                continue;
            if (SamePlace(p, a) || SamePlace(p, b) || SamePlace(p, c))
                continue;
            if (Cross(ax, ay, bx, by, px, py) >= 0 && Cross(bx, by, cx, cy, px, py) >= 0 && Cross(cx, cy, ax, ay, px, py) >= 0)
                return false;
        }
        return true;
    }

    private static bool Inside(double ax, double ay, double bx, double by, double cx, double cy, double px, double py)
    {
        double d1 = Cross(ax, ay, bx, by, px, py);
        double d2 = Cross(bx, by, cx, cy, px, py);
        double d3 = Cross(cx, cy, ax, ay, px, py);
        bool negative = d1 < 0 || d2 < 0 || d3 < 0;
        bool positive = d1 > 0 || d2 > 0 || d3 > 0;
        return !(negative && positive);
    }

    private void Emit(int a, int b, int c)
    {
        int t = _triangles++;
        _tri[t * 3] = _slot[a];
        _tri[t * 3 + 1] = _slot[b];
        _tri[t * 3 + 2] = _slot[c];
    }

    private void Unlink(int node)
    {
        _next[_prev[node]] = _next[node];
        _prev[_next[node]] = _prev[node];
    }

    // FLIPS

    private static long Key(int a, int b) => ((long)a << 32) | (uint)b;

    private static long Undirected(int a, int b) => a < b ? Key(a, b) : Key(b, a);

    private void MarkFixedEdges()
    {
        _fixed.Clear();
        for (int ring = 0; ring < _ringStart.Count; ring++)
        {
            int count = RingCount(ring), start = _ringStart[ring];
            if (count < 3)
                continue;
            for (int i = 0; i < count; i++)
                _fixed.Add(Undirected(start + i, start + (i + 1) % count));
        }
    }

    private void Flip()
    {
        _halfEdges.Clear();
        _stack.Clear();
        for (int t = 0; t < _triangles; t++)
        {
            for (int i = 0; i < 3; i++)
            {
                _halfEdges[Key(_tri[t * 3 + i], _tri[t * 3 + (i + 1) % 3])] = t * 3 + i;
                _stack.Add(t * 3 + i);
            }
        }

        // flips settle in exact maths, a float rounding near a cocircular four could chase its own tail without this
        long budget = 32L * _triangles + 1024;
        while (_stack.Count > 0 && budget > 0)
        {
            int edge = _stack[^1];
            _stack.RemoveAt(_stack.Count - 1);
            int t = edge / 3, i = edge % 3;
            int a = _tri[t * 3 + i], b = _tri[t * 3 + (i + 1) % 3], c = _tri[t * 3 + (i + 2) % 3];
            if (_fixed.Contains(Undirected(a, b)) || !_halfEdges.TryGetValue(Key(b, a), out int twin))
                continue;
            int u = twin / 3, j = twin % 3;
            int d = _tri[u * 3 + (j + 2) % 3];
            if (d == c || !InCircle(a, b, c, d))
                continue;
            if (Cross(_x[a], _y[a], _x[d], _y[d], _x[c], _y[c]) <= 0 || Cross(_x[d], _y[d], _x[b], _y[b], _x[c], _y[c]) <= 0)
                continue;

            budget--;
            _halfEdges.Remove(Key(a, b));
            _halfEdges.Remove(Key(b, a));
            Set(t, a, d, c);
            Set(u, d, b, c);
            _stack.Add(t * 3);
            _stack.Add(t * 3 + 2);
            _stack.Add(u * 3);
            _stack.Add(u * 3 + 1);
        }
    }

    private void Set(int t, int a, int b, int c)
    {
        _tri[t * 3] = a;
        _tri[t * 3 + 1] = b;
        _tri[t * 3 + 2] = c;
        _halfEdges[Key(a, b)] = t * 3;
        _halfEdges[Key(b, c)] = t * 3 + 1;
        _halfEdges[Key(c, a)] = t * 3 + 2;
    }

    // d strictly inside the circle through a, b, c taken counter-clockwise
    private bool InCircle(int a, int b, int c, int d)
    {
        double adx = _x[a] - _x[d], ady = _y[a] - _y[d];
        double bdx = _x[b] - _x[d], bdy = _y[b] - _y[d];
        double cdx = _x[c] - _x[d], cdy = _y[c] - _y[d];
        double det = (adx * adx + ady * ady) * (bdx * cdy - cdx * bdy)
            - (bdx * bdx + bdy * bdy) * (adx * cdy - cdx * ady)
            + (cdx * cdx + cdy * cdy) * (adx * bdy - bdx * ady);
        return det > 1e-12;
    }

    // PLANE

    // least squares plane through the points, normal along the least spread, sign as it falls out of the solve
    public static bool FitPlane(ReadOnlySpan<float3> points, out float3 centroid, out float3 normal)
    {
        centroid = float3.Zero;
        normal = float3.Forward;
        if (points.Length == 0)
            return false;
        double cx = 0, cy = 0, cz = 0;
        foreach (var p in points)
        {
            cx += p.x;
            cy += p.y;
            cz += p.z;
        }
        cx /= points.Length;
        cy /= points.Length;
        cz /= points.Length;
        centroid = new float3((float)cx, (float)cy, (float)cz);

        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var p in points)
        {
            double dx = p.x - cx, dy = p.y - cy, dz = p.z - cz;
            xx += dx * dx;
            xy += dx * dy;
            xz += dx * dz;
            yy += dy * dy;
            yz += dy * dz;
            zz += dz * dz;
        }
        Span<double> m = stackalloc double[9] { xx, xy, xz, xy, yy, yz, xz, yz, zz };
        Span<double> v = stackalloc double[9] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        Jacobi(m, v);
        int smallest = 0;
        for (int i = 1; i < 3; i++)
        {
            if (m[i * 4] < m[smallest * 4])
                smallest = i;
        }
        var found = new float3((float)v[smallest], (float)v[3 + smallest], (float)v[6 + smallest]);
        if (!(found.LengthSquared > 1e-20f) || !float.IsFinite(found.LengthSquared))
            return false;
        normal = found.Normalized;
        return true;
    }

    // symmetric 3x3 to its eigen basis in place, eigenvalues down the diagonal, vectors in the columns of v
    private static void Jacobi(Span<double> m, Span<double> v)
    {
        for (int sweep = 0; sweep < 32; sweep++)
        {
            double off = m[1] * m[1] + m[2] * m[2] + m[5] * m[5];
            double diagonal = m[0] * m[0] + m[4] * m[4] + m[8] * m[8];
            if (off <= 1e-30 * diagonal || off < 1e-300)
                return;
            for (int p = 0; p < 2; p++)
            {
                for (int q = p + 1; q < 3; q++)
                {
                    double apq = m[p * 3 + q];
                    if (System.Math.Abs(apq) < 1e-300)
                        continue;
                    double app = m[p * 3 + p], aqq = m[q * 3 + q];
                    double theta = (aqq - app) / (2 * apq);
                    double t = System.Math.Sign(theta) / (System.Math.Abs(theta) + System.Math.Sqrt(theta * theta + 1));
                    if (theta == 0)
                        t = 1;
                    double c = 1 / System.Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < 3; k++)
                    {
                        double mkp = m[k * 3 + p], mkq = m[k * 3 + q];
                        m[k * 3 + p] = c * mkp - s * mkq;
                        m[k * 3 + q] = s * mkp + c * mkq;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        double mpk = m[p * 3 + k], mqk = m[q * 3 + k];
                        m[p * 3 + k] = c * mpk - s * mqk;
                        m[q * 3 + k] = s * mpk + c * mqk;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        double vkp = v[k * 3 + p], vkq = v[k * 3 + q];
                        v[k * 3 + p] = c * vkp - s * vkq;
                        v[k * 3 + q] = s * vkp + c * vkq;
                    }
                }
            }
        }
    }
}
