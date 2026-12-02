// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public static class CubemapHarmonics
{
    private const int SamplesPerEdge = 32;

    public static SphericalHarmonicsL2 Project(byte[][] faces, int faceSize, bool hdr)
    {
        if (faces == null || faces.Length != 6 || faceSize <= 0)
            throw new ArgumentException("A cubemap needs six square faces", nameof(faces));

        int stride = System.Math.Max(1, faceSize / SamplesPerEdge);
        int samples = faceSize / stride;
        int pixel = hdr ? 8 : 4;
        Span<float> basis = stackalloc float[SphericalHarmonicsL2.Count];
        var sum = default(SphericalHarmonicsL2);
        double weightTotal = 0;
        float step = 2f / samples;

        for (int f = 0; f < 6; f++)
        {
            var face = faces[f];
            if (face == null || face.Length < faceSize * faceSize * pixel)
                continue;
            for (int sy = 0; sy < samples; sy++)
            {
                int y = sy * stride + stride / 2;
                float t = (y + 0.5f) / faceSize;
                for (int sx = 0; sx < samples; sx++)
                {
                    int x = sx * stride + stride / 2;
                    float s = (x + 0.5f) / faceSize;
                    var ray = CubemapProjector.FaceDirection((CubemapFace)f, s, t);
                    float length = ray.Length;
                    float weight = step * step / (length * length * length);
                    var light = Read(face, (y * faceSize + x) * pixel, hdr);

                    SphericalHarmonics.Basis(ray / length, basis);
                    for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
                        sum[i] += light * (basis[i] * weight);
                    weightTotal += weight;
                }
            }
        }

        if (weightTotal <= 0)
            return default;
        // grid weights sum slightly off 4 pi, ffs, rescale so a flat cube gives flat output
        float normalize = (float)(4.0 * System.Math.PI / weightTotal);
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
            sum[i] *= normalize;
        return sum;
    }

    // a sky drawn by a shader has no picture to read, so its light comes from the same function sampled on the same
    // grid of face directions as a cubemap - xlinka
    public static SphericalHarmonicsL2 Project(Func<float3, float3> radiance)
    {
        Span<float> basis = stackalloc float[SphericalHarmonicsL2.Count];
        var sum = default(SphericalHarmonicsL2);
        double weightTotal = 0;
        float step = 2f / SamplesPerEdge;
        for (int f = 0; f < 6; f++)
        {
            for (int y = 0; y < SamplesPerEdge; y++)
            {
                float t = (y + 0.5f) / SamplesPerEdge;
                for (int x = 0; x < SamplesPerEdge; x++)
                {
                    float s = (x + 0.5f) / SamplesPerEdge;
                    var ray = CubemapProjector.FaceDirection((CubemapFace)f, s, t);
                    float length = ray.Length;
                    float weight = step * step / (length * length * length);
                    var direction = ray / length;
                    var light = radiance(direction);
                    SphericalHarmonics.Basis(direction, basis);
                    for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
                        sum[i] += light * (basis[i] * weight);
                    weightTotal += weight;
                }
            }
        }
        float normalize = (float)(4.0 * System.Math.PI / weightTotal);
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
            sum[i] *= normalize;
        return sum;
    }

    // where a camera filming one face looks and which way is up on its picture, world axes like FaceDirection,
    // mirrored when the cameras picture runs right to left against the faces own pixels. a cameras right is
    // forward x up
    public static void FaceView(CubemapFace face, out float3 forward, out float3 up, out bool mirrored)
    {
        forward = CubemapProjector.FaceDirection(face, 0.5f, 0.5f);
        up = CubemapProjector.FaceDirection(face, 0.5f, 0f) - forward;
        var right = CubemapProjector.FaceDirection(face, 1f, 0.5f) - forward;
        mirrored = float3.Dot(float3.Cross(forward, up), right) < 0f;
    }

    // six square camera pictures, top row first, one per face in CubemapFace order filmed along FaceView. flipped
    // into the faces own layout where the camera sees it mirrored, then projected
    public static SphericalHarmonicsL2 ProjectViews(byte[][] views, int size, bool hdr)
    {
        if (views == null || views.Length != 6 || size <= 0)
            throw new ArgumentException("A cubemap needs six square faces", nameof(views));
        int pixel = hdr ? 8 : 4;
        var faces = new byte[6][];
        for (int f = 0; f < 6; f++)
        {
            var view = views[f];
            FaceView((CubemapFace)f, out _, out _, out bool mirrored);
            if (!mirrored || view == null || view.Length < size * size * pixel)
            {
                faces[f] = view!;
                continue;
            }
            var face = new byte[size * size * pixel];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                    Buffer.BlockCopy(view, (y * size + x) * pixel, face, (y * size + size - 1 - x) * pixel, pixel);
            }
            faces[f] = face;
        }
        return Project(faces, size, hdr);
    }

    // radiance averaged over the whole sphere, linear RGB
    public static float3 Average(in SphericalHarmonicsL2 harmonics) => harmonics.sh0 * 0.2820948f;

    private static float3 Read(byte[] face, int at, bool hdr)
    {
        if (hdr)
        {
            return new float3(
                Finite((float)BinaryPrimitives.ReadHalfLittleEndian(face.AsSpan(at))),
                Finite((float)BinaryPrimitives.ReadHalfLittleEndian(face.AsSpan(at + 2))),
                Finite((float)BinaryPrimitives.ReadHalfLittleEndian(face.AsSpan(at + 4))));
        }
        return new float3(
            ColorSpace.GammaToLinear(face[at] / 255f),
            ColorSpace.GammaToLinear(face[at + 1] / 255f),
            ColorSpace.GammaToLinear(face[at + 2] / 255f));
    }

    private static float Finite(float value) => float.IsFinite(value) && value > 0f ? value : 0f;
}
