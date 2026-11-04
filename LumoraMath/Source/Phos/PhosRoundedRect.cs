// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public class PhosRoundedRect : PhosShape
{
    public const int MaxCornerSegments = 32;

    private const float QuarterTurn = MathF.PI * 0.5f;

    public PhosVertex FirstVertex;

    // in ring mode this is the INNER rect, the band grows outward from it
    public float2 Size = float2.One;

    public float CornerRadius = 0.1f;

    // negative follows CornerRadius, else bottom corners use this. each clamps on its own, top + bottom never exceed height -xlinka
    public float BottomCornerRadius = -1f;

    // ring mode only
    public float RimWidth = 0.01f;

    public float2 UVScale = float2.One;

    public float2 UVOffset = float2.Zero;

    public bool UseColors;

    public color UpperLeftColor = color.White;

    public color UpperRightColor = color.White;

    public color LowerLeftColor = color.White;

    public color LowerRightColor = color.White;

    // arc subdivisions per corner. 1 gives a bevel, not a square, the arc still has two endpoints
    public readonly int CornerSegments;

    public readonly bool Ring;

    public readonly bool DualSided;

    private readonly int _loopCount;
    private readonly int _sideVertices;
    private readonly int _totalVertices;
    private readonly int _totalTriangles;

    public color? Color
    {
        get => UseColors ? UpperLeftColor : null;
        set
        {
            if (!value.HasValue)
            {
                UseColors = false;
                return;
            }
            UseColors = true;
            UpperLeftColor = value.Value;
            UpperRightColor = value.Value;
            LowerLeftColor = value.Value;
            LowerRightColor = value.Value;
        }
    }

    public PhosRoundedRect(PhosTriangleSubmesh submesh, int cornerSegments = 6, bool ring = false, bool dualSided = false)
        : base(submesh.Mesh)
    {
        CornerSegments = System.Math.Clamp(cornerSegments, 1, MaxCornerSegments);
        Ring = ring;
        DualSided = dualSided;

        _loopCount = 4 * (CornerSegments + 1);
        _sideVertices = Ring ? _loopCount * 2 : _loopCount + 1;
        _totalVertices = _sideVertices * (DualSided ? 2 : 1);
        _totalTriangles = (Ring ? _loopCount * 2 : _loopCount) * (DualSided ? 2 : 1);

        Mesh.HasNormals = true;
        Mesh.HasTangents = true;
        Mesh.HasUV0s = true;

        FirstVertex = AddGeometry(submesh);
    }

    // past half the SHORT side the arcs cross and the outline folds inside out
    public static float ClampRadius(in float2 size, float radius)
    {
        float limit = MathF.Min(MathF.Abs(size.x), MathF.Abs(size.y)) * 0.5f;
        return System.Math.Clamp(radius, 0f, MathF.Max(0f, limit));
    }

    public override void Remove()
    {
        Mesh.RemoveVertices(FirstVertex.Index, _totalVertices, updateSubmeshes: false);
        base.Remove();
    }

    public override void Update()
    {
        Mesh.HasColors = UseColors;
        // CheckColors only allocates while the flag is OFF and IncreaseVertexCount only grows an existing buffer, so
        // vertices added before colours went on leave the flag set with no buffer. what a mess
        // toggle it off and on again to get one
        if (UseColors && Mesh.RawColors.Length < Mesh.VertexCount)
        {
            Mesh.HasColors = false;
            Mesh.CheckColors();
        }

        float2 half = Size * 0.5f;
        float radius = ClampRadius(Size, CornerRadius);
        _bottomRadius = BottomCornerRadius < 0f ? radius : ClampRadius(Size, BottomCornerRadius);

        if (Ring)
        {
            float rim = MathF.Max(0f, RimWidth);
            WriteRingSide(FirstVertex.Index, half, radius, rim, float3.Forward, 1f);
            if (DualSided)
                WriteRingSide(FirstVertex.Index + _sideVertices, half, radius, rim, float3.Backward, -1f);
            return;
        }

        WriteFilledSide(FirstVertex.Index, half, radius, float3.Forward, 1f);
        if (DualSided)
            WriteFilledSide(FirstVertex.Index + _sideVertices, half, radius, float3.Backward, -1f);
    }

    // resolved once per Update, keeps OutlinePoint a pure lookup
    private float _bottomRadius;

    private PhosVertex AddGeometry(PhosTriangleSubmesh submesh)
    {
        PhosMesh mesh = submesh.Mesh;

        mesh.IncreaseVertexCount(_totalVertices);
        PhosVertex firstVertex = mesh.GetVertex(mesh.VertexCount - _totalVertices);
        int firstVertexIndex = firstVertex.IndexUnsafe;

        int firstTriangle = 0;
        for (int i = 0; i < _totalTriangles; i++)
        {
            PhosTriangle triangle = submesh.AddTriangle();
            if (i == 0)
                firstTriangle = triangle.IndexUnsafe;
            AllTriangles?.Add(triangle);
        }

        int triIndex = firstTriangle;
        Wind(submesh, firstVertexIndex, ref triIndex, front: true);
        if (DualSided)
            Wind(submesh, firstVertexIndex + _sideVertices, ref triIndex, front: false);

        return firstVertex;
    }

    // outline runs CCW seen from +Z and front faces wind CW, so the +Z side is emitted reversed, the -Z side keeps natural order
    private void Wind(PhosTriangleSubmesh submesh, int baseIndex, ref int triIndex, bool front)
    {
        if (Ring)
        {
            int inner = baseIndex;
            int outer = baseIndex + _loopCount;
            for (int i = 0; i < _loopCount; i++)
            {
                int next = (i + 1) % _loopCount;
                if (front)
                {
                    submesh.SetTriangle(triIndex++, inner + i, outer + next, outer + i);
                    submesh.SetTriangle(triIndex++, inner + i, inner + next, outer + next);
                }
                else
                {
                    submesh.SetTriangle(triIndex++, inner + i, outer + i, outer + next);
                    submesh.SetTriangle(triIndex++, inner + i, outer + next, inner + next);
                }
            }
            return;
        }

        int center = baseIndex;
        int loop = baseIndex + 1;
        for (int i = 0; i < _loopCount; i++)
        {
            int next = (i + 1) % _loopCount;
            if (front)
                submesh.SetTriangle(triIndex++, center, loop + next, loop + i);
            else
                submesh.SetTriangle(triIndex++, center, loop + i, loop + next);
        }
    }

    private void WriteFilledSide(int baseIndex, float2 half, float radius, float3 normal, float tangentW)
    {
        WriteVertex(baseIndex, float2.Zero, half, normal, tangentW);

        for (int i = 0; i < _loopCount; i++)
            WriteVertex(baseIndex + 1 + i, OutlinePoint(i, half, radius, 0f), half, normal, tangentW);
    }

    // both loops share the corner centres so the band keeps constant width through the arcs too. UVs span the OUTER
    // bounds so the inner loop lands inside 0..1
    private void WriteRingSide(int baseIndex, float2 half, float radius, float rim, float3 normal, float tangentW)
    {
        float2 outerHalf = half + new float2(rim, rim);

        for (int i = 0; i < _loopCount; i++)
            WriteVertex(baseIndex + i, OutlinePoint(i, half, radius, 0f), outerHalf, normal, tangentW);

        for (int i = 0; i < _loopCount; i++)
            WriteVertex(baseIndex + _loopCount + i, OutlinePoint(i, half, radius, rim), outerHalf, normal, tangentW);
    }

    // corner 0 is upper right, the walk runs CCW. grow pushes the point out along the corner's own radius, that makes
    // the ring's outer loop
    private float2 OutlinePoint(int index, float2 half, float radius, float grow)
    {
        int corner = index / (CornerSegments + 1);
        int step = index % (CornerSegments + 1);
        float angle = (corner + (float)step / CornerSegments) * QuarterTurn;

        float signX = corner == 0 || corner == 3 ? 1f : -1f;
        float signY = corner <= 1 ? 1f : -1f;
        // corners 0 and 1 top, 2 and 3 bottom
        if (corner > 1)
            radius = _bottomRadius;

        float centerX = half.x - radius;
        float centerY = half.y - radius;
        float arc = radius + grow;

        return new float2(
            signX * centerX + MathF.Cos(angle) * arc,
            signY * centerY + MathF.Sin(angle) * arc);
    }

    private void WriteVertex(int index, float2 local, float2 uvHalf, float3 normal, float tangentW)
    {
        float3 position = new float3(local.x, local.y, 0f);
        float2 span = new float2(MathF.Max(uvHalf.x * 2f, 1e-6f), MathF.Max(uvHalf.y * 2f, 1e-6f));
        float u = (local.x + uvHalf.x) / span.x;
        float fromBottom = (local.y + uvHalf.y) / span.y;
        // V IS TOP-ORIGIN, same rule as PhosQuad. corner colours keep bottom-origin, named for where each sits -xlinka
        float v = 1f - fromBottom;

        Mesh.RawPositions[index] = Rotation * position + Position;
        Mesh.RawNormals[index] = Rotation * normal;
        // flip the tangent sign not the tangent, that mirrors the binormal so a normal map still reads right on the back side
        Mesh.RawTangents[index] = new float4(Rotation * float3.Right, tangentW);
        Mesh.RawUV0s[index] = new float2(u, v) * UVScale + UVOffset;

        if (!UseColors)
            return;

        var top = color.Lerp(UpperLeftColor, UpperRightColor, u);
        var bottom = color.Lerp(LowerLeftColor, LowerRightColor, u);
        Mesh.RawColors[index] = color.Lerp(bottom, top, fromBottom);
    }
}
