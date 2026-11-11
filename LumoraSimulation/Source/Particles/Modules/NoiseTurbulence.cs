// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

// 3D simplex noise, about -1 to 1, with its gradient. gradient is in noise space, per unit of the input
// so a caller scaling the input by a frequency gets the same magnitude at every frequency -xlinka
public static class SimplexNoise
{
    private const float F3 = 1f / 3f;
    private const float G3 = 1f / 6f;
    // brings the 0.5 radius kernels peak to about 1, 0.988 the largest over 200000 random points
    private const float Scale = 76f;

    // the 12 cube edge directions, x y z per entry
    private static readonly float[] Grad =
    {
        1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1, 0,
        1, 0, 1, -1, 0, 1, 1, 0, -1, -1, 0, -1,
        0, 1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1,
    };

    private static readonly byte[] Perm = BuildPermutation();

    // perm % 12 * 3, straight to a gradients first float
    private static readonly byte[] PermGrad = BuildGrad(Perm);

    private static byte[] BuildPermutation()
    {
        // fixed shuffle of 0..255 so every machine draws the same field. seeds move the domain not the table
        var table = new byte[256];
        for (int i = 0; i < 256; i++)
            table[i] = (byte)i;
        uint state = 0x2545F491u;
        for (int i = 255; i > 0; i--)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int j = (int)(state % (uint)(i + 1));
            (table[i], table[j]) = (table[j], table[i]);
        }
        // room past 512 so ii + 1 + perm[..] never runs off the end
        var doubled = new byte[514];
        for (int i = 0; i < doubled.Length; i++)
            doubled[i] = table[i & 255];
        return doubled;
    }

    private static byte[] BuildGrad(byte[] perm)
    {
        var grad = new byte[perm.Length];
        for (int i = 0; i < perm.Length; i++)
            grad[i] = (byte)(perm[i] % 12 * 3);
        return grad;
    }

    public static float Sample(float x, float y, float z) => Evaluate(x, y, z, false, out _);

    public static float Sample(float x, float y, float z, out float3 gradient) => Evaluate(x, y, z, true, out gradient);

    // table reads through refs, every index masked to 0..255 plus at most 2, inside the padded tables
    // no fucking bounds checks and inlined corners took a sixth on swirl to a third on plain off the module at 8192 particles
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Evaluate(float x, float y, float z, bool withGradient, out float3 gradient)
    {
        float s = (x + y + z) * F3;
        int i = FastFloor(x + s);
        int j = FastFloor(y + s);
        int k = FastFloor(z + s);
        float t = (i + j + k) * G3;
        float x0 = x - (i - t);
        float y0 = y - (j - t);
        float z0 = z - (k - t);

        int i1, j1, k1, i2, j2, k2;
        if (x0 >= y0)
        {
            if (y0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
            else if (x0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1; }
            else { i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1; }
        }
        else
        {
            if (y0 < z0) { i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1; }
            else if (x0 < z0) { i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1; }
            else { i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
        }

        float x1 = x0 - i1 + G3, y1 = y0 - j1 + G3, z1 = z0 - k1 + G3;
        float x2 = x0 - i2 + 2f * G3, y2 = y0 - j2 + 2f * G3, z2 = z0 - k2 + 2f * G3;
        float x3 = x0 - 1f + 3f * G3, y3 = y0 - 1f + 3f * G3, z3 = z0 - 1f + 3f * G3;

        int ii = i & 255;
        int jj = j & 255;
        int kk = k & 255;
        ref byte perm = ref MemoryMarshal.GetArrayDataReference(Perm);
        ref byte grad = ref MemoryMarshal.GetArrayDataReference(PermGrad);
        ref float table = ref MemoryMarshal.GetArrayDataReference(Grad);
        int g0 = Unsafe.Add(ref grad, ii + Unsafe.Add(ref perm, jj + Unsafe.Add(ref perm, kk)));
        int g1 = Unsafe.Add(ref grad, ii + i1 + Unsafe.Add(ref perm, jj + j1 + Unsafe.Add(ref perm, kk + k1)));
        int g2 = Unsafe.Add(ref grad, ii + i2 + Unsafe.Add(ref perm, jj + j2 + Unsafe.Add(ref perm, kk + k2)));
        int g3 = Unsafe.Add(ref grad, ii + 1 + Unsafe.Add(ref perm, jj + 1 + Unsafe.Add(ref perm, kk + 1)));

        float n = 0f;
        float dx = 0f, dy = 0f, dz = 0f;
        Corner(ref table, x0, y0, z0, g0, withGradient, ref n, ref dx, ref dy, ref dz);
        Corner(ref table, x1, y1, z1, g1, withGradient, ref n, ref dx, ref dy, ref dz);
        Corner(ref table, x2, y2, z2, g2, withGradient, ref n, ref dx, ref dy, ref dz);
        Corner(ref table, x3, y3, z3, g3, withGradient, ref n, ref dx, ref dy, ref dz);

        gradient = new float3(dx * Scale, dy * Scale, dz * Scale);
        return n * Scale;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Corner(ref float table, float x, float y, float z, int g, bool withGradient, ref float n, ref float dx,
        ref float dy, ref float dz)
    {
        // radius 0.5 not the usual 0.6. past 0.5 a corner still reaches points of the next simplex which never count
        // it
        // so the field steps at every cell face, gradient lying its arse off there
        float t = 0.5f - x * x - y * y - z * z;
        if (t <= 0f)
            return;
        float gx = Unsafe.Add(ref table, g), gy = Unsafe.Add(ref table, g + 1), gz = Unsafe.Add(ref table, g + 2);
        float dot = gx * x + gy * y + gz * z;
        float t2 = t * t;
        float t4 = t2 * t2;
        n += t4 * dot;
        if (!withGradient)
            return;
        // d/dp of t^4 * dot = t^4 * grad - 8 t^3 * dot * p
        float falloff = -8f * t2 * t * dot;
        dx += t4 * gx + falloff * x;
        dy += t4 * gy + falloff * y;
        dz += t4 * gz + falloff * z;
    }

    private static int FastFloor(float v)
    {
        int i = (int)v;
        return v < i ? i - 1 : i;
    }
}

// Plain uses three noise fields as the force. Swirl takes their curl, no sinks or sources, so particles eddy instead
// of bunching
// Scroll slides the field through space, Evolution morphs it in place
public sealed class NoiseTurbulenceForce : PositionModuleBase
{
    // the curl's rms is 6.31 times one field's over 200000 random points, so swirl and plain push about as hard
    internal const float SwirlNormalize = 0.1585f;

    public ParticleForceMode Mode = ParticleForceMode.Additive;
    public float Strength = 1f;

    // field features per metre
    public float Frequency = 1f;

    // 1 to 4 layers, each twice as fine and half as strong as the last
    public int Octaves = 1;

    public bool Swirl = true;

    // m/s the field travels, sim space
    public float3 Scroll;

    // how fast the field morphs in place
    public float Evolution = 0.3f;

    // added to the system's seed so two modules on one system draw different fields
    public int Seed;

    // seconds the field has run, advanced every step. set it to line two systems up
    public float Time;

    private float3 _offsetX, _offsetY, _offsetZ;
    private float3 _scrolled;
    private float _evolved;
    private int _seedUsed = int.MinValue;
    private int _systemSeedUsed = int.MinValue;

    // each channel morphs along its own axis, so the field changes shape instead of sliding as one block
    private static readonly float3 EvolveX = new float3(0.57735f, 0.57735f, 0.57735f);
    private static readonly float3 EvolveY = new float3(-0.57735f, 0.57735f, -0.57735f);
    private static readonly float3 EvolveZ = new float3(0.57735f, -0.57735f, -0.57735f);

    public override ParticleSimPhase Phase => ParticleSimPhase.Force;

    public override void PrepareUpdate(float deltaTime)
    {
        Time += deltaTime;
        int systemSeed = Simulation.Seed;
        if (Seed != _seedUsed || systemSeed != _systemSeedUsed)
        {
            _seedUsed = Seed;
            _systemSeedUsed = systemSeed;
            uint mixed = (uint)systemSeed * 0x9E3779B1u ^ (uint)Seed * 0x85EBCA77u;
            _offsetX = OffsetFrom(ref mixed);
            _offsetY = OffsetFrom(ref mixed);
            _offsetZ = OffsetFrom(ref mixed);
        }
        _scrolled = Scroll * Time;
        _evolved = Evolution * Time;
    }

    private static float3 OffsetFrom(ref uint state)
        => new float3(Next(ref state), Next(ref state), Next(ref state));

    // -256 to 256, far enough apart that the three fields share nothing
    private static float Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state >> 8) * (512f / 16777216f) - 256f;
    }

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        if (PositionModule == null)
            return;
        var positions = Simulation.RenderPositions.Slice(offset, count);
        var velocities = PositionModule.Velocities.Slice(offset, count);
        float frequency = MathF.Max(Frequency, 1e-4f);
        int octaves = System.Math.Clamp(Octaves, 1, 4);
        bool swirl = Swirl;
        var scrolled = _scrolled;
        var ox = _offsetX + EvolveX * _evolved;
        var oy = _offsetY + EvolveY * _evolved;
        var oz = _offsetZ + EvolveZ * _evolved;
        float strength = Strength;
        var mode = Mode;

        float amplitudeSum = 0f;
        float amp = 1f;
        for (int o = 0; o < octaves; o++)
        {
            amplitudeSum += amp;
            amp *= 0.5f;
        }
        float normalize = 1f / amplitudeSum;
        if (swirl)
            normalize *= SwirlNormalize;

        for (int i = 0; i < count; i++)
        {
            var p = (positions[i] - scrolled) * frequency;
            var force = float3.Zero;
            float amplitude = 1f;
            float scale = 1f;
            for (int o = 0; o < octaves; o++)
            {
                var q = p * scale;
                if (swirl)
                {
                    SimplexNoise.Sample(q.x + ox.x, q.y + ox.y, q.z + ox.z, out var gx);
                    SimplexNoise.Sample(q.x + oy.x, q.y + oy.y, q.z + oy.z, out var gy);
                    SimplexNoise.Sample(q.x + oz.x, q.y + oz.y, q.z + oz.z, out var gz);
                    force += new float3(gz.y - gy.z, gx.z - gz.x, gy.x - gx.y) * amplitude;
                }
                else
                {
                    force += new float3(
                        SimplexNoise.Sample(q.x + ox.x, q.y + ox.y, q.z + ox.z),
                        SimplexNoise.Sample(q.x + oy.x, q.y + oy.y, q.z + oy.z),
                        SimplexNoise.Sample(q.x + oz.x, q.y + oz.y, q.z + oz.z)) * amplitude;
                }
                amplitude *= 0.5f;
                scale *= 2f;
            }
            force *= normalize;
            ParticleForceHelper.Apply(ref velocities[i], mode, in force, strength, deltaTime);
        }
    }
}
