// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Procedural Meshes")]
public class CylinderMesh : ProceduralMesh
{

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    public readonly Sync<int> Segments;

    public readonly Sync<float2> UVScale;

    public readonly Sync<bool> Caps;

    private PhosCylinder? cylinder;
    private float _radius;
    private float _height;
    private int _segments;
    private float2 _uvScale;
    private bool _caps;

    public CylinderMesh()
    {
        Radius = new Sync<float>(this, 1f);
        Height = new Sync<float>(this, 1f);
        Segments = new Sync<int>(this, 32);
        UVScale = new Sync<float2>(this, new float2(1f, 1f));
        Caps = new Sync<bool>(this, true);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(Radius);
        SubscribeToChanges(Height);
        SubscribeToChanges(Segments);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(Caps);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        // snapshot to locals, the build runs off thread
        _radius = Radius.Value;
        _height = Height.Value;
        _segments = Segments.Value;
        _uvScale = UVScale.Value;
        _caps = Caps.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        // Segments and caps are baked into the geometry layout, changing either rebuilds
        bool rebuild = cylinder != null && (cylinder.Segments != _segments || cylinder.Caps != _caps);

        uploadHint[MeshUploadHint.Flag.Geometry] = cylinder == null || rebuild;

        if (cylinder == null || rebuild)
        {
            if (cylinder != null)
            {
                mesh.Clear();
            }

            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            cylinder = new PhosCylinder(submesh, _segments, _caps);
        }

        cylinder.Radius = _radius;
        cylinder.Height = _height;
        cylinder.UVScale = _uvScale;

        cylinder.Update();
    }

    protected override void ClearMeshData()
    {
        cylinder = null;
    }
}
