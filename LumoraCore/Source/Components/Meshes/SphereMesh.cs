// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class SphereMesh : ProceduralMesh
{

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    public readonly Sync<int> Segments;

    public readonly Sync<int> Rings;

    public readonly Sync<SphereShading> Shading;

    public readonly Sync<float2> UVScale;

    [OldName("DualSided")]
    public readonly Sync<bool> DoubleSided;

    private PhosSphere? sphere;
    private PhosTriangleSubmesh? _submesh;
    private float _radius;
    private int _segments;
    private int _rings;
    private float2 _uvScale;
    private SphereShading _shading;

    public SphereMesh()
    {
        Radius = new Sync<float>(this, 0.5f);
        Segments = new Sync<int>(this, 32);
        Rings = new Sync<int>(this, 16);
        Shading = new Sync<SphereShading>(this, SphereShading.Smooth);
        UVScale = new Sync<float2>(this, float2.One);
        DoubleSided = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(Radius);
        SubscribeToChanges(Segments);
        SubscribeToChanges(Rings);
        SubscribeToChanges(Shading);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(DoubleSided);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        // snapshot to locals, the build runs off thread
        _radius = Radius.Value;
        _segments = LuminaMath.Clamp(Segments.Value, 3, 256);
        _rings = LuminaMath.Clamp(Rings.Value, 3, 256);
        _uvScale = UVScale.Value;
        _shading = Shading.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool geometryChanged = false;

        if (sphere == null || sphere.Segments != _segments || sphere.Rings != _rings || sphere.Shading != _shading)
        {
            if (sphere != null)
            {
                sphere.Remove();
                if (_submesh != null)
                    mesh.Submeshes.Remove(_submesh);
            }

            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            sphere = new PhosSphere(_submesh, _segments, _rings, _shading);
            geometryChanged = true;
        }

        sphere.Radius = _radius;
        sphere.UVScale = _uvScale;

        sphere.Update();

        meshChanges[MeshChanges.Part.Geometry] = geometryChanged;
    }

    protected override void ClearMeshData()
    {
        sphere = null;
        _submesh = null;
    }

    public void CreateSphereCollider()
    {
        var collider = Slot.AttachComponent<SphereCollider>();
        collider.Radius.CreateDrive(() => Radius.Value);
    }
}
