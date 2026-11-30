// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Godot.Hooks;

internal static class TextureStreamMath
{
    public const int StreamFromEdge = 2048;
    public const int FloorEdge = 1024;
    public const double NearestMetres = 0.05;
    public const double Coverage = 0.9;

    // levels in a chain that runs down to 1x1, the renderer's own count
    public static int LevelCount(int width, int height)
    {
        int levels = 1;
        int w = Math.Max(1, width), h = Math.Max(1, height);
        while (w > 1 || h > 1)
        {
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
            levels++;
        }
        return levels;
    }

    // one level of a 4x4 block format, every side rounded up to whole blocks, 8 or 16 bytes a block
    public static long LevelBytes(int width, int height, int level, int blockBytes)
    {
        if (level < 0 || level > 30)
            return 0;
        long w = Math.Max(1, width >> level);
        long h = Math.Max(1, height >> level);
        return (w + 3) / 4 * ((h + 3) / 4) * blockBytes;
    }

    // where each level starts in the packed chain, plus the end, levels + 1 entries
    public static long[] Offsets(int width, int height, int blockBytes)
    {
        int levels = LevelCount(width, height);
        var offsets = new long[levels + 1];
        for (int level = 0; level < levels; level++)
            offsets[level + 1] = offsets[level] + LevelBytes(width, height, level, blockBytes);
        return offsets;
    }

    public static long ChainBytes(int width, int height, int blockBytes)
    {
        long total = 0;
        int levels = LevelCount(width, height);
        for (int level = 0; level < levels; level++)
            total += LevelBytes(width, height, level, blockBytes);
        return total;
    }

    // how many top levels a picture may give up, long edge 2048 up, never a top under 1024, and every top it can sit
    // at a whole number of blocks on both sides
    public static int MaxDrop(int width, int height)
    {
        if (Math.Max(width, height) < StreamFromEdge || (width & 3) != 0 || (height & 3) != 0)
            return 0;
        int drop = 0;
        while (drop < 16)
        {
            int next = drop + 1;
            int w = width >> next, h = height >> next;
            if (Math.Max(w, h) < FloorEdge || w < 4 || h < 4 || (w & 3) != 0 || (h & 3) != 0)
                break;
            drop = next;
        }
        return drop;
    }

    // how many top levels a picture nothing samples may give up, every top it can sit at a whole number of blocks on
    // both sides down to one block. no floor and any size, nothing reads it -xlinka
    public static int DeepDrop(int width, int height)
    {
        if (width < 4 || height < 4 || (width & 3) != 0 || (height & 3) != 0)
            return 0;
        int drop = 0;
        while (drop < 16)
        {
            int next = drop + 1;
            int w = width >> next, h = height >> next;
            if (w < 4 || h < 4 || (w & 3) != 0 || (h & 3) != 0)
                break;
            drop = next;
        }
        return drop;
    }

    // texels one pixel covers, squared. width*height texels over the unit square, density in UV area per square metre
    // of surface, uvScale the tiling, metresPerPixel what one pixel spans at the surface
    public static double TexelsPerPixelSquared(int width, int height, double density, double uvScale, double metresPerPixel)
        => (double)width * height * density * uvScale * uvScale * metresPerPixel * metresPerPixel;

    // top level a use needs, whatever the sampler would pick less one for margin. anything unknown keeps level 0
    public static int WantedLevel(int width, int height, double density, double uvScale, double metresPerPixel, int maxDrop)
    {
        if (maxDrop <= 0)
            return 0;
        double rho = TexelsPerPixelSquared(width, height, density, uvScale, metresPerPixel);
        if (double.IsNaN(rho) || !(rho > 0.0))
            return 0;
        if (double.IsPositiveInfinity(rho))
            return maxDrop;
        double drop = Math.Floor(0.5 * Math.Log2(rho)) - 1.0;
        if (drop <= 0.0)
            return 0;
        return drop >= maxDrop ? maxDrop : (int)drop;
    }

    public static double PixelsPerRadian(double pixelHeight, double fovYDegrees)
    {
        double half = Math.Clamp(fovYDegrees, 1.0, 179.0) * Math.PI / 360.0;
        return pixelHeight / (2.0 * Math.Tan(half));
    }

    public static double DistanceToBox(double x, double y, double z, double lowX, double lowY, double lowZ,
        double highX, double highY, double highZ)
    {
        double dx = Math.Max(Math.Max(lowX - x, 0.0), x - highX);
        double dy = Math.Max(Math.Max(lowY - y, 0.0), y - highY);
        double dz = Math.Max(Math.Max(lowZ - z, 0.0), z - highZ);
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // UV area per unit of surface area that this share of the surface meets or beats, area weighted. each triangle
    // counts the thinner of its two directions squared since anisotropic filtering picks its level off the thin one,
    // so a stretched map reads finer levels than its area says
    // positions xyz, uvs uv, three indices a triangle. zero area triangles get skipped, ones whose UVs collapse count
    // as zero. NaN when no triangle has an area -xlinka
    public static double CoveringDensity(ReadOnlySpan<float> positions, ReadOnlySpan<float> uvs, ReadOnlySpan<int> indices, double coverage)
    {
        int vertices = Math.Min(positions.Length / 3, uvs.Length / 2);
        int triangles = indices.Length / 3;
        if (vertices <= 0 || triangles <= 0)
            return double.NaN;
        var densities = new double[triangles];
        var areas = new double[triangles];
        int count = 0;
        double total = 0.0;
        for (int t = 0; t < triangles; t++)
        {
            int i0 = indices[t * 3], i1 = indices[t * 3 + 1], i2 = indices[t * 3 + 2];
            if ((uint)i0 >= (uint)vertices || (uint)i1 >= (uint)vertices || (uint)i2 >= (uint)vertices)
                continue;
            double minor = MinorDensity(positions, uvs, i0, i1, i2, out double area);
            if (!(area > 0.0) || double.IsNaN(minor) || double.IsInfinity(minor) || double.IsInfinity(area))
                continue;
            densities[count] = minor;
            areas[count] = area;
            total += area;
            count++;
        }
        if (count == 0 || !(total > 0.0))
            return double.NaN;
        Array.Sort(densities, areas, 0, count);
        // slack so a share of exactly 1 - coverage stays out when 1 - 0.9 rounds under 0.1, bloody floats
        double allowed = (1.0 - Math.Clamp(coverage, 0.0, 1.0)) * total * (1.0 + 1e-9);
        double below = 0.0;
        for (int i = 0; i < count; i++)
        {
            if (below + areas[i] > allowed)
                return densities[i];
            below += areas[i];
        }
        return densities[count - 1];
    }

    // smaller singular value of the triangles plane to UV map squared, and the triangles area
    public static double MinorDensity(ReadOnlySpan<float> positions, ReadOnlySpan<float> uvs, int i0, int i1, int i2, out double area)
    {
        double e1x = positions[i1 * 3] - (double)positions[i0 * 3];
        double e1y = positions[i1 * 3 + 1] - (double)positions[i0 * 3 + 1];
        double e1z = positions[i1 * 3 + 2] - (double)positions[i0 * 3 + 2];
        double e2x = positions[i2 * 3] - (double)positions[i0 * 3];
        double e2y = positions[i2 * 3 + 1] - (double)positions[i0 * 3 + 1];
        double e2z = positions[i2 * 3 + 2] - (double)positions[i0 * 3 + 2];
        double cx = e1y * e2z - e1z * e2y;
        double cy = e1z * e2x - e1x * e2z;
        double cz = e1x * e2y - e1y * e2x;
        double twice = Math.Sqrt(cx * cx + cy * cy + cz * cz);
        double a = Math.Sqrt(e1x * e1x + e1y * e1y + e1z * e1z);
        double longest = Math.Max(a * a, Math.Max(e2x * e2x + e2y * e2y + e2z * e2z,
            (e2x - e1x) * (e2x - e1x) + (e2y - e1y) * (e2y - e1y) + (e2z - e1z) * (e2z - e1z)));
        area = 0.0;
        if (!(twice > 1e-12 * longest) || !(a > 0.0) || double.IsNaN(twice))
            return double.NaN;
        area = 0.5 * twice;

        // triangle in its own plane, e1 along x and e2 at (along, up)
        double along = (e1x * e2x + e1y * e2y + e1z * e2z) / a;
        double up = twice / a;
        double t1u = uvs[i1 * 2] - (double)uvs[i0 * 2];
        double t1v = uvs[i1 * 2 + 1] - (double)uvs[i0 * 2 + 1];
        double t2u = uvs[i2 * 2] - (double)uvs[i0 * 2];
        double t2v = uvs[i2 * 2 + 1] - (double)uvs[i0 * 2 + 1];
        if (double.IsNaN(t1u + t1v + t2u + t2v) || double.IsInfinity(t1u + t1v + t2u + t2v))
            return double.NaN;

        // UV per unit of surface, the UV edges times the inverse of the plane edges
        double inv = 1.0 / (a * up);
        double j00 = t1u * up * inv;
        double j01 = (t2u * a - t1u * along) * inv;
        double j10 = t1v * up * inv;
        double j11 = (t2v * a - t1v * along) * inv;
        double frob = j00 * j00 + j01 * j01 + j10 * j10 + j11 * j11;
        double det = Math.Abs(j00 * j11 - j01 * j10);
        double root = Math.Sqrt(Math.Max(0.0, frob * frob - 4.0 * det * det));
        return Math.Max(0.0, 0.5 * (frob - root));
    }

    // least area a unit square on any plane takes under this linear map, the two smallest singular values multiplied
    // or the determinant over the largest. row major -xlinka
    public static double SmallestAreaScale(double m00, double m01, double m02, double m10, double m11, double m12,
        double m20, double m21, double m22)
    {
        double det = Math.Abs(m00 * (m11 * m22 - m12 * m21) - m01 * (m10 * m22 - m12 * m20) + m02 * (m10 * m21 - m11 * m20));
        if (!(det > 0.0) || double.IsNaN(det))
            return 0.0;

        // M^T M, symmetric
        double a00 = m00 * m00 + m10 * m10 + m20 * m20;
        double a11 = m01 * m01 + m11 * m11 + m21 * m21;
        double a22 = m02 * m02 + m12 * m12 + m22 * m22;
        double a01 = m00 * m01 + m10 * m11 + m20 * m21;
        double a02 = m00 * m02 + m10 * m12 + m20 * m22;
        double a12 = m01 * m02 + m11 * m12 + m21 * m22;
        double largest = LargestEigenvalue(a00, a11, a22, a01, a02, a12);
        return largest > 0.0 ? det / Math.Sqrt(largest) : 0.0;
    }

    // largest eigenvalue of a symmetric 3x3, the closed form over the characteristic cubic
    public static double LargestEigenvalue(double a00, double a11, double a22, double a01, double a02, double a12)
    {
        double off = a01 * a01 + a02 * a02 + a12 * a12;
        if (off <= 1e-30 * (a00 * a00 + a11 * a11 + a22 * a22))
            return Math.Max(a00, Math.Max(a11, a22));
        double q = (a00 + a11 + a22) / 3.0;
        double b00 = a00 - q, b11 = a11 - q, b22 = a22 - q;
        double p = Math.Sqrt((b00 * b00 + b11 * b11 + b22 * b22 + 2.0 * off) / 6.0);
        if (!(p > 0.0))
            return q;
        double inv = 1.0 / p;
        double c00 = b00 * inv, c11 = b11 * inv, c22 = b22 * inv;
        double c01 = a01 * inv, c02 = a02 * inv, c12 = a12 * inv;
        double r = 0.5 * (c00 * (c11 * c22 - c12 * c12) - c01 * (c01 * c22 - c12 * c02) + c02 * (c01 * c12 - c11 * c02));
        double phi = Math.Acos(Math.Clamp(r, -1.0, 1.0)) / 3.0;
        return q + 2.0 * p * Math.Cos(phi);
    }
}
