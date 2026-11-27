// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks.Particles;

// point surface layout as the renderer reports it, position 3 floats in the vertex stream, colour 4 bytes plus UV and
// UV2 2 floats each in the attribute stream. any other layout takes the full upload
public readonly struct PointVertexLayout
{
    public const int VertexWords = 3;

    public readonly int AttributeWords;
    public readonly int ColorWord;
    public readonly int UVWord;
    public readonly int UV2Word;

    private PointVertexLayout(int attributeWords, int colorWord, int uvWord, int uv2Word)
    {
        AttributeWords = attributeWords;
        ColorWord = colorWord;
        UVWord = uvWord;
        UV2Word = uv2Word;
    }

    public static PointVertexLayout Packed => new(5, 0, 1, 3);

    public static bool TryFrom(int vertexStride, int attributeStride, int colorOffset, int uvOffset, int uv2Offset, out PointVertexLayout layout)
    {
        layout = default;
        if (!BitConverter.IsLittleEndian || vertexStride != VertexWords * 4 || attributeStride != 20)
            return false;
        if (((colorOffset | uvOffset | uv2Offset) & 3) != 0 || colorOffset < 0 || uvOffset < 0 || uv2Offset < 0)
            return false;
        if (colorOffset + 4 > attributeStride || uvOffset + 8 > attributeStride || uv2Offset + 8 > attributeStride)
            return false;
        if (Overlap(colorOffset, 4, uvOffset, 8) || Overlap(colorOffset, 4, uv2Offset, 8) || Overlap(uvOffset, 8, uv2Offset, 8))
            return false;
        layout = new PointVertexLayout(attributeStride / 4, colorOffset / 4, uvOffset / 4, uv2Offset / 4);
        return true;
    }

    private static bool Overlap(int a, int aLength, int b, int bLength) => a < b + bLength && b < a + aLength;
}

// one vertex a particle. position as is, colour rounded to 8 bits after dividing by its brightest channel past 1,
// UV.y carries that back so HDR still glows, size in UV.x, flipbook frame in UV2.x. size 0 parks the vertex outside
// the view which is how points past the live count stay unseen -xlinka
public sealed class ParticlePointPacker
{
    private readonly ParticleDrawOrder _drawOrder = new();
    private float[] _vertices = Array.Empty<float>();
    private uint[] _attributes = Array.Empty<uint>();
    private int _attributeWords;

    public float[] Vertices => _vertices;

    public uint[] Attributes => _attributes;

    // points the buffers hold. the surface on the GPU must be exactly this many
    public int Capacity { get; private set; }

    public int Count { get; private set; }

    public float3 BoundsMin { get; private set; }
    public float3 BoundsMax { get; private set; }

    // true when the capacity moved and the GPU side has to be made again
    public bool Reserve(int count, in PointVertexLayout layout)
    {
        int capacity = ParticleInstancePacker.CapacityFor(count, Capacity);
        if (capacity == Capacity && _attributeWords == layout.AttributeWords && _vertices.Length == capacity * PointVertexLayout.VertexWords)
            return false;
        Capacity = capacity;
        _attributeWords = layout.AttributeWords;
        _vertices = new float[capacity * PointVertexLayout.VertexWords];
        _attributes = new uint[capacity * layout.AttributeWords];
        return true;
    }

    public int Pack(in ParticleRenderSource source, in ParticleDrawSettings settings, in ParticleDrawSpace space, in ParticleView view,
        in PointVertexLayout layout)
    {
        int count = System.Math.Min(source.Count, Capacity);
        Count = count;
        if (count == 0)
        {
            BoundsMin = float3.Zero;
            BoundsMax = float3.Zero;
            return 0;
        }

        bool sorted = _drawOrder.Sort(in source, settings.Sort, in space, in view, Capacity);
        var order = _drawOrder.Order;
        var vertices = _vertices;
        var attributes = _attributes;
        int words = layout.AttributeWords;
        int colorWord = layout.ColorWord;
        int uvWord = layout.UVWord;
        int uv2Word = layout.UV2Word;
        bool hasFrames = settings.UseFrames && source.Frames.Length >= count;
        float inverseFrames = settings.FrameCount > 1 ? 1f / settings.FrameCount : 0f;
        float scale = settings.SizeScale;

        var positions = source.Positions;
        var sizes = source.Sizes;
        var colors = MemoryMarshal.Cast<colorHDR, Vector128<float>>(source.Colors);
        var frames = source.Frames;
        var low = Vector128.Create(float.MaxValue);
        var high = Vector128.Create(float.MinValue);
        var full = Vector128.Create(255f);
        var half = Vector128.Create(0.5f);
        float largest = 0f;

        for (int k = 0; k < count; k++)
        {
            int i = sorted ? order[k] : k;
            var p = positions[i];
            int v = k * PointVertexLayout.VertexWords;
            vertices[v] = p.x;
            vertices[v + 1] = p.y;
            vertices[v + 2] = p.z;

            var size = sizes[i];
            float s = MathF.Max(size.x, size.y) * scale;

            // all four channels at once, rounded and clamped, narrowed to bytes in r, g, b, a order
            var c = colors[i];
            float divide = MathF.Max(MathF.Max(c.GetElement(0), MathF.Max(c.GetElement(1), c.GetElement(2))), 1f);
            float toByte = 255f / divide;
            var channels = c * Vector128.Create(toByte, toByte, toByte, 255f) + half;
            channels = Vector128.Min(Vector128.Max(channels, Vector128<float>.Zero), full);
            var whole = Vector128.ConvertToInt32(channels);
            var narrow = Vector128.Narrow(Vector128.Narrow(whole, whole), Vector128.Narrow(whole, whole));

            int a = k * words;
            attributes[a + colorWord] = narrow.AsUInt32().ToScalar();
            attributes[a + uvWord] = BitConverter.SingleToUInt32Bits(s);
            attributes[a + uvWord + 1] = BitConverter.SingleToUInt32Bits(divide);
            float frame = 0f;
            if (hasFrames)
            {
                float t = frames[i] * inverseFrames;
                frame = t - MathF.Floor(t);
            }
            attributes[a + uv2Word] = BitConverter.SingleToUInt32Bits(frame);
            attributes[a + uv2Word + 1] = 0u;

            var point = Vector128.Create(p.x, p.y, p.z, p.z);
            low = Vector128.Min(low, point);
            high = Vector128.Max(high, point);
            largest = MathF.Max(largest, s);
        }

        float pad = largest + 1e-3f;
        BoundsMin = new float3(low.GetElement(0) - pad, low.GetElement(1) - pad, low.GetElement(2) - pad);
        BoundsMax = new float3(high.GetElement(0) + pad, high.GetElement(1) + pad, high.GetElement(2) + pad);
        return count;
    }

    // the points the last pack drew past this one's count get size 0 and leave the view. returns the points the
    // attribute upload has to cover
    public int ParkTail(int previous, in PointVertexLayout layout)
    {
        int end = System.Math.Min(System.Math.Max(previous, Count), Capacity);
        int words = layout.AttributeWords;
        for (int k = Count; k < end; k++)
            _attributes[k * words + layout.UVWord] = 0u;
        return end;
    }
}
