// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Avatar;

// the picture's circle as one mesh: the initial's disc, the dark gap round it and, when the plate's ring wears the plain
// material, that ring too. bands in vertex colour on the plate material so the three cost one draw. same polygon the
// rounded quads made, 48 sides, the bands share their edges so nothing seams -xlinka
[ComponentCategory("Hidden")]
public sealed class NameplateDiscMesh : ProceduralMesh
{
    // a full circle in the corner steps a rounded quad of radius half its size uses, 4 corners of 12
    public const int Sides = 48;

    public readonly Sync<float> Radius;
    public readonly Sync<float> Gap;
    // zero leaves the ring out, a plate whose ring moves draws it with its own shader
    public readonly Sync<float> Ring;
    public readonly Sync<color> DiscColor;
    public readonly Sync<color> GapColor;
    public readonly Sync<color> RingColor;

    private PhosTriangleSubmesh? _submesh;
    private float _radius;
    private float _gap;
    private float _ring;
    private color _disc;
    private color _gapColor;
    private color _ringColor;

    public NameplateDiscMesh()
    {
        Radius = new Sync<float>(this, 0.05f);
        Gap = new Sync<float>(this, 0.002f);
        Ring = new Sync<float>(this, 0f);
        DiscColor = new Sync<color>(this, color.White);
        GapColor = new Sync<color>(this, color.Black);
        RingColor = new Sync<color>(this, color.White);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Radius);
        SubscribeToChanges(Gap);
        SubscribeToChanges(Ring);
        SubscribeToChanges(DiscColor);
        SubscribeToChanges(GapColor);
        SubscribeToChanges(RingColor);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _radius = Radius.Value;
        _gap = Gap.Value;
        _ring = Ring.Value;
        _disc = DiscColor.Value;
        _gapColor = GapColor.Value;
        _ringColor = RingColor.Value;
    }

    // vertex layout, fixed: the centre, then 48 on the disc's edge, then two loops for the gap and two for the ring. a
    // ring of width zero folds onto its inner loop and draws nothing
    private const int Centre = 0;
    private const int DiscEdge = 1;
    private const int GapInner = DiscEdge + Sides;
    private const int GapOuter = GapInner + Sides;
    private const int RingInner = GapOuter + Sides;
    private const int RingOuter = RingInner + Sides;
    private const int VertexTotal = RingOuter + Sides;

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool build = _submesh == null;
        meshChanges[MeshChanges.Part.Geometry] = build;
        if (build)
        {
            mesh.Clear();
            mesh.HasUV0s = true;
            mesh.HasNormals = true;
            mesh.HasColors = true;
            mesh.IncreaseVertexCount(VertexTotal);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            for (int i = 0; i < Sides; i++)
            {
                int next = (i + 1) % Sides;
                _submesh.AddTriangle(Centre, DiscEdge + next, DiscEdge + i);
                Band(GapInner, GapOuter, i, next);
                Band(RingInner, RingOuter, i, next);
            }
        }

        float edge = _radius + _gap + _ring;
        Put(mesh, Centre, 0f, 0f, 0f, edge, _disc);
        for (int i = 0; i < Sides; i++)
        {
            float angle = i * (2f * System.MathF.PI / Sides);
            float x = System.MathF.Cos(angle), y = System.MathF.Sin(angle);
            Put(mesh, DiscEdge + i, x, y, _radius, edge, _disc);
            Put(mesh, GapInner + i, x, y, _radius, edge, _gapColor);
            Put(mesh, GapOuter + i, x, y, _radius + _gap, edge, _gapColor);
            Put(mesh, RingInner + i, x, y, _radius + _gap, edge, _ringColor);
            Put(mesh, RingOuter + i, x, y, edge, edge, _ringColor);
        }
    }

    private void Band(int inner, int outer, int i, int next)
    {
        _submesh!.AddTriangle(inner + i, inner + next, outer + next);
        _submesh.AddTriangle(inner + i, outer + next, outer + i);
    }

    private static void Put(PhosMesh mesh, int index, float x, float y, float radius, float edge, in color tint)
    {
        mesh.RawPositions[index] = new float3(x * radius, y * radius, 0f);
        mesh.RawNormals[index] = float3.Backward;
        float span = System.MathF.Max(edge * 2f, 1e-6f);
        mesh.RawUV0s[index] = new float2(x * radius / span + 0.5f, 0.5f - y * radius / span);
        mesh.RawColors[index] = tint;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
    }
}
