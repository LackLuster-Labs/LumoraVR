// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class CircleMesh : ProceduralMesh
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    public readonly Sync<int> Segments;

    // degrees, 360 is a closed disc, less leaves a wedge
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("Arc")]
    public readonly Sync<float> SweepAngle;

    public readonly Sync<floatQ> Rotation;

    public readonly Sync<float2> UVScale;

    [OldName("ScaleUVWithSize")]
    public readonly Sync<bool> UVPerMetre;

    // fan has a real centre vertex for radial textures or shading to interpolate toward
    // off, the disc is one polygon triangulated from its first rim vertex, cheaper and identical on flat unlit
    [OldName("TriangleFan")]
    public readonly Sync<bool> CentreVertex;

    private PhosCircle? _circle;
    private float _radius;
    private int _segments;
    private float _arc;
    private floatQ _rotation;
    private float2 _uvScale;
    private bool _triangleFan;

    public CircleMesh()
    {
        Radius = new Sync<float>(this, 0.5f);
        Segments = new Sync<int>(this, 32);
        SweepAngle = new Sync<float>(this, 360f);
        Rotation = new Sync<floatQ>(this, floatQ.Identity);
        UVScale = new Sync<float2>(this, float2.One);
        UVPerMetre = new Sync<bool>(this, false);
        CentreVertex = new Sync<bool>(this, true);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(Radius);
        SubscribeToChanges(Segments);
        SubscribeToChanges(SweepAngle);
        SubscribeToChanges(Rotation);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(UVPerMetre);
        SubscribeToChanges(CentreVertex);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _radius = Radius.Value;
        _segments = System.Math.Clamp(Segments.Value, 3, 512);
        _arc = System.Math.Clamp(SweepAngle.Value, 0f, 360f) * (System.MathF.PI / 180f);
        _rotation = Rotation.Value;
        _triangleFan = CentreVertex.Value;

        _uvScale = UVScale.Value;
        if (UVPerMetre.Value)
            _uvScale *= _radius;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool rebuild = _circle != null
            && (_circle.Segments != _segments || _circle.TriangleFan != _triangleFan);

        meshChanges[MeshChanges.Part.Geometry] = _circle == null || rebuild;

        if (_circle == null || rebuild)
        {
            if (_circle != null)
                mesh.Clear();

            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _circle = new PhosCircle(submesh, _segments, _triangleFan);
        }

        _circle.Radius = _radius;
        _circle.Arc = _arc;
        _circle.UVScale = _uvScale;
        _circle.Rotation = _rotation;
        _circle.Update();
    }

    protected override void ClearMeshData()
    {
        _circle = null;
    }
}
