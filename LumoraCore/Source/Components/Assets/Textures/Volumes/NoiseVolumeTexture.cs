// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// Stored as noise * 0.5 + 0.5; Signed sampling restores the direction. Identical settings produce identical texels.
[ComponentCategory("Assets/Volume Textures")]
public sealed class NoiseVolumeTexture : ProceduralVolumeTexture
{
    public readonly Sync<int3> Size;

    // two volumes with different seeds share nothing
    public readonly Sync<int> Seed;

    // features across the box on each axis
    public readonly Sync<float3> Scale;

    // slides the pattern through the box
    public readonly Sync<float3> Offset;

    // each octave adds detail at twice the frequency and costs another noise evaluation a texel
    [Range(1, 8, "F0")]
    public readonly Sync<int> Octaves;

    // how much each octave keeps of the one before
    [Range(0.05f, 0.95f, "0.00")]
    public readonly Sync<float> Persistence;

    public readonly Sync<VolumeNoiseChannels> Channels;

    // half floats keep the fine steps a force field needs, bytes take half the memory
    public readonly Sync<VolumeTexelFormat> Format;

    public NoiseVolumeTexture()
    {
        Size = new Sync<int3>(this, new int3(64, 64, 64));
        Seed = new Sync<int>(this, 0);
        Scale = new Sync<float3>(this, new float3(4f, 4f, 4f));
        Offset = new Sync<float3>(this, float3.Zero);
        Octaves = new Sync<int>(this, 3);
        Persistence = new Sync<float>(this, 0.5f);
        Channels = new Sync<VolumeNoiseChannels>(this, VolumeNoiseChannels.Grey);
        Format = new Sync<VolumeTexelFormat>(this, VolumeTexelFormat.Rgba8);
    }

    private readonly record struct Settings(int3 Size, int Seed, float3 Scale, float3 Offset, int Octaves, float Persistence,
        VolumeNoiseChannels Channels, VolumeTexelFormat Format);

    protected override Func<Task<VolumeTexels?>>? PrepareBuild(out object key, out bool srgb)
    {
        var size = Size.Value;
        var settings = new Settings(
            new int3(System.Math.Clamp(size.x, 1, VolumeTexels.MaxEdge), System.Math.Clamp(size.y, 1, VolumeTexels.MaxEdge),
                System.Math.Clamp(size.z, 1, VolumeTexels.MaxEdge)),
            Seed.Value, Scale.Value, Offset.Value, System.Math.Clamp(Octaves.Value, 1, 8),
            System.Math.Clamp(Persistence.Value, 0.05f, 0.95f), Channels.Value, Format.Value);
        key = settings;
        srgb = false;
        if (!VolumeTexels.Fits(settings.Size.x, settings.Size.y, settings.Size.z))
            return null;
        return () => Task.FromResult<VolumeTexels?>(Generate(settings));
    }

    private static VolumeTexels Generate(Settings s)
    {
        int width = s.Size.x, height = s.Size.y, depth = s.Size.z;
        var format = s.Format;
        int channels = s.Channels == VolumeNoiseChannels.Independent ? 4 : 1;

        // seeds move the domain, the table stays fixed, as every noise here does
        var random = new SeededRandom(s.Seed);
        var shifts = new float3[channels];
        for (int c = 0; c < channels; c++)
            shifts[c] = new float3(random.Range(-256f, 256f), random.Range(-256f, 256f), random.Range(-256f, 256f));

        float normal = 0f;
        for (int o = 0; o < s.Octaves; o++)
            normal += MathF.Pow(s.Persistence, o);
        float inverse = 1f / normal;

        var level = new byte[(long)width * height * depth * VolumeTexels.BytesPer(format)];
        Parallel.For(0, depth, z =>
        {
            Span<float> values = stackalloc float[4];
            float w = (z + 0.5f) / depth * s.Scale.z + s.Offset.z;
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height * s.Scale.y + s.Offset.y;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width * s.Scale.x + s.Offset.x;
                    for (int c = 0; c < channels; c++)
                    {
                        var shift = shifts[c];
                        float px = u + shift.x, py = v + shift.y, pz = w + shift.z;
                        float total = 0f, amplitude = 1f;
                        for (int o = 0; o < s.Octaves; o++)
                        {
                            total += Simplex.Noise3D(px, py, pz) * amplitude;
                            amplitude *= s.Persistence;
                            px *= 2f;
                            py *= 2f;
                            pz *= 2f;
                        }
                        values[c] = total * inverse * 0.5f + 0.5f;
                    }
                    var texel = channels == 4
                        ? new colorHDR(values[0], values[1], values[2], values[3])
                        : new colorHDR(values[0], values[0], values[0], 1f);
                    VolumeTexels.Write(level, format, (z * height + y) * width + x, texel);
                }
            }
        });
        return VolumeTexels.Create(width, height, depth, format, level);
    }
}
