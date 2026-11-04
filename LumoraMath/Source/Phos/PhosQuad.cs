// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public class PhosQuad : PhosShape
{
    public const int TOTAL_VERTICES = 4;
    public const int TOTAL_TRIANGLES = 2;

    public readonly PhosTriangleSubmesh Submesh;

    public float2 Size = float2.One;

    public float2 Pivot;

    public float2 UVScale = float2.One;

    public float2 UVOffset = float2.Zero;

    public PhosVertex FirstVertex;

    public PhosTriangle Triangle0;

    public PhosTriangle Triangle1;

    public bool UseColors;

    public color UpperLeftColor;

    public color UpperRightColor;

    public color LowerLeftColor;

    public color LowerRightColor;

    public color? Color
    {
        get
        {
            if (!UseColors)
                return null;
            return UpperLeftColor;
        }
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

    public PhosQuad(PhosVertex firstVertex) : base(firstVertex.Mesh)
    {
        FirstVertex = firstVertex;
        Submesh = null!; // Will be set later
    }

    public PhosQuad(PhosTriangleSubmesh submesh) : base(submesh.Mesh)
    {
        Submesh = submesh;

        // Set channel flags before adding vertices so their arrays are sized. - xlinka
        Mesh.HasUV0s = true;
        Mesh.HasNormals = true;
        Mesh.HasTangents = true;

        Mesh.IncreaseVertexCount(TOTAL_VERTICES);
        FirstVertex = Mesh.GetVertex(Mesh.VertexCount - TOTAL_VERTICES);
        int firstVertexIndex = FirstVertex.IndexUnsafe;

        var quadTriangles = Submesh.AddQuadAsTriangles(
            firstVertexIndex,
            firstVertexIndex + 1,
            firstVertexIndex + 2,
            firstVertexIndex + 3
        );
        Triangle0 = quadTriangles.first;
        Triangle1 = quadTriangles.second;
    }

    public override void Remove()
    {
        Submesh.Remove(Triangle1);
        Submesh.Remove(Triangle0);
        Mesh.RemoveVertices(FirstVertex.Index, TOTAL_VERTICES, updateSubmeshes: false);
        base.Remove();
    }

    public override void Update()
    {
        Mesh.HasColors = UseColors;
        UpdateUnsafe(FirstVertex.Index);
    }

    public void UpdateUnsafe(int index)
    {
        PhosMesh mesh = Mesh;
        float2 halfSize = Size / 2f;

        // IncreaseVertexCount ran before UseColors was set, make sure the color buffer exists
        if (UseColors)
            mesh.CheckColors();

        for (int i = 0; i < 4; i++)
        {
            float3 cornerPos;
            float2 cornerUV;

            switch (i)
            {
                // V IS TOP-ORIGIN, the renderer samples V=0 at row 0, rule stated in TextureVariantStore -xlinka
                case 0: // Upper left
                    cornerPos = new float3(-halfSize.x, halfSize.y, 0f);
                    cornerUV = new float2(0f, 0f);
                    break;
                case 1: // Upper right
                    cornerPos = new float3(halfSize.x, halfSize.y, 0f);
                    cornerUV = new float2(1f, 0f);
                    break;
                case 2: // Lower right
                    cornerPos = new float3(halfSize.x, -halfSize.y, 0f);
                    cornerUV = new float2(1f, 1f);
                    break;
                case 3: // Lower left
                    cornerPos = new float3(-halfSize.x, -halfSize.y, 0f);
                    cornerUV = new float2(0f, 1f);
                    break;
                default:
                    cornerPos = float3.Zero;
                    cornerUV = float2.Zero;
                    break;
            }

            cornerPos -= new float3(Pivot.x, Pivot.y, 0f);

            cornerUV = cornerUV * UVScale + UVOffset;

            cornerPos = Rotation * cornerPos + Position;

            int vertexIndex = index + i;

            mesh.RawPositions[vertexIndex] = cornerPos;
            mesh.RawUV0s[vertexIndex] = cornerUV;
            mesh.RawNormals[vertexIndex] = Rotation * float3.Backward;
            mesh.RawTangents[vertexIndex] = new float4(Rotation * float3.Right, -1f);

            if (UseColors)
            {
                // color array sized before HasColors was on, resize it
                if (mesh.RawColors.Length <= vertexIndex)
                {
                    mesh.HasColors = false;
                    mesh.CheckColors();
                }
                mesh.RawColors[vertexIndex] = GetColor(i);
            }
        }
    }

    public color GetColor(int index)
    {
        return index switch
        {
            0 => UpperLeftColor,
            1 => UpperRightColor,
            2 => LowerRightColor,
            3 => LowerLeftColor,
            _ => color.White,
        };
    }
}
