// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Fluids;

// vertex buffer = float3 positions 12 B, then octahedral normals 2 x 16 bit UNORM 4 B, 4 B padding at the end
// attribute buffer per vertex = COLOR RGBA8 4 B at 0, CUSTOM0 RGBA half 8 B at 4, stride 12
// index buffer = 16 bit up to 65,536 vertices, else 32 bit. storage writes are 32 bit so 16 bit indices go as whole
// quads
// use MeshAddSurface, MeshAddSurfaceFromArrays bloody adds a tangent (8 B normals, buffer vertices x 20, no padding) -xlinka
public static class FluidMeshLayout
{
    public const int PositionStride = 12;
    public const int NormalStride = 4;
    public const int VertexBufferPadding = 4;
    public const int AttributeStride = 12;
    public const int ColorOffset = 0;
    public const int Custom0Offset = 4;
    public const int QuadIndices = 6;
    public const int Index16VertexLimit = 65536;

    public static int NormalOffset(int vertexCount) => vertexCount * PositionStride;

    public static int VertexBufferBytes(int vertexCount) => vertexCount * (PositionStride + NormalStride) + VertexBufferPadding;

    public static int AttributeBufferBytes(int vertexCount) => vertexCount * AttributeStride;

    public static int IndexStride(int vertexCount) => vertexCount > 0 && vertexCount <= Index16VertexLimit ? 2 : 4;

    // capacity in indices, rounded up to whole quads
    public static int IndexBufferBytes(int vertexCount, int indexCapacity)
    {
        int quads = (indexCapacity + QuadIndices - 1) / QuadIndices;
        return quads * QuadIndices * IndexStride(vertexCount);
    }
}
