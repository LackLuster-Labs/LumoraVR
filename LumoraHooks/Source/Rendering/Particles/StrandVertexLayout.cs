// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks.Particles;

// byte layout of a strand surface as the renderer reports it, positions 3 floats in the vertex stream, colour 4 bytes
// and UV 2 floats in the attribute stream. a surface that comes back any other way takes the full upload instead -xlinka
public readonly struct StrandVertexLayout
{
    public const int VertexWords = 3;

    // attribute stream, in 4 byte words
    public readonly int AttributeWords;
    public readonly int ColorWord;
    public readonly int UVWord;

    private StrandVertexLayout(int attributeWords, int colorWord, int uvWord)
    {
        AttributeWords = attributeWords;
        ColorWord = colorWord;
        UVWord = uvWord;
    }

    public static bool TryFrom(int vertexStride, int attributeStride, int colorOffset, int uvOffset, out StrandVertexLayout layout)
    {
        layout = default;
        if (!BitConverter.IsLittleEndian)
            return false;
        if (vertexStride != VertexWords * 4 || attributeStride != 12)
            return false;
        if (colorOffset < 0 || uvOffset < 0 || (colorOffset & 3) != 0 || (uvOffset & 3) != 0)
            return false;
        if (colorOffset + 4 > attributeStride || uvOffset + 8 > attributeStride)
            return false;
        // the colour's word and the two UV words must not overlap
        if (colorOffset < uvOffset + 8 && uvOffset < colorOffset + 4)
            return false;
        layout = new StrandVertexLayout(attributeStride / 4, colorOffset / 4, uvOffset / 4);
        return true;
    }

    // ring r joined to ring r+1 for every r, two triangles a quad
    public static void FillIndices(Span<int> indices, int rings)
    {
        int o = 0;
        for (int r = 0; r + 1 < rings; r++)
        {
            int a = r * 2;
            indices[o] = a;
            indices[o + 1] = a + 1;
            indices[o + 2] = a + 2;
            indices[o + 3] = a + 1;
            indices[o + 4] = a + 3;
            indices[o + 5] = a + 2;
            o += 6;
        }
    }

    public static int IndexCount(int rings) => System.Math.Max(0, rings - 1) * 6;
}

public readonly struct PackedStrandSink : IStrandVertexSink
{
    private readonly float[] _vertices;
    private readonly uint[] _attributes;
    private readonly int _attributeWords;
    private readonly int _colorWord;
    private readonly int _uvWord;

    public PackedStrandSink(float[] vertices, uint[] attributes, in StrandVertexLayout layout)
    {
        _vertices = vertices;
        _attributes = attributes;
        _attributeWords = layout.AttributeWords;
        _colorWord = layout.ColorWord;
        _uvWord = layout.UVWord;
    }

    public void Vertex(int index, in float3 position, in colorHDR color, float u, float v)
    {
        int o = index * StrandVertexLayout.VertexWords;
        _vertices[o] = position.x;
        _vertices[o + 1] = position.y;
        _vertices[o + 2] = position.z;
        int a = index * _attributeWords;
        _attributes[a + _colorWord] = PackColor(in color);
        _attributes[a + _uvWord] = BitConverter.SingleToUInt32Bits(u);
        _attributes[a + _uvWord + 1] = BitConverter.SingleToUInt32Bits(v);
    }

    public void Ring(int index, in float3 minus, in float3 plus, in colorHDR color, float u)
    {
        int o = index * StrandVertexLayout.VertexWords;
        var vertices = _vertices;
        vertices[o] = minus.x;
        vertices[o + 1] = minus.y;
        vertices[o + 2] = minus.z;
        vertices[o + 3] = plus.x;
        vertices[o + 4] = plus.y;
        vertices[o + 5] = plus.z;
        uint packed = PackColor(in color);
        uint ub = BitConverter.SingleToUInt32Bits(u);
        int a = index * _attributeWords;
        var attributes = _attributes;
        attributes[a + _colorWord] = packed;
        attributes[a + _uvWord] = ub;
        attributes[a + _uvWord + 1] = 0u;
        a += _attributeWords;
        attributes[a + _colorWord] = packed;
        attributes[a + _uvWord] = ub;
        attributes[a + _uvWord + 1] = OneBits;
    }

    private const uint OneBits = 0x3F800000u;

    public void Collapse(int index, in float3 position)
    {
        int o = index * StrandVertexLayout.VertexWords;
        _vertices[o] = position.x;
        _vertices[o + 1] = position.y;
        _vertices[o + 2] = position.z;
    }

    // r, g, b, a bytes in memory order
    public static uint PackColor(in colorHDR c)
        => Unorm8(c.r) | (Unorm8(c.g) << 8) | (Unorm8(c.b) << 16) | (Unorm8(c.a) << 24);

    // what the renderer does to a colour array its handed, scaled, clamped, truncated. HDR clamps at 1
    public static uint Unorm8(float value)
    {
        double scaled = value * 255.0;
        if (!(scaled > 0.0))
            return 0u;
        return scaled >= 255.0 ? 255u : (uint)scaled;
    }
}
