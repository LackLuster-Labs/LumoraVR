// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class BoxMesh : ProceduralMesh
{

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size;

    public readonly Sync<float3> UVScale;

    [OldName("ScaleUVWithSize")]
    public readonly Sync<bool> UVPerMetre;

    private PhosBox? box;
    private float3 _size;
    private float3 _uvScale;
    private bool _scaleUVWithSize;

    public BoxMesh()
    {
        Size = new Sync<float3>(this, float3.One);
        UVScale = new Sync<float3>(this, float3.One);
        UVPerMetre = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(Size);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(UVPerMetre);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        // snapshot to locals, the build runs off thread
        _size = Size.Value;
        _uvScale = UVScale.Value;
        _scaleUVWithSize = UVPerMetre.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        meshChanges[MeshChanges.Part.Geometry] = box == null;

        if (box == null)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            box = new PhosBox(submesh);
        }

        box.Size = _size;

        if (_scaleUVWithSize)
        {
            box.UVScale = _uvScale * _size;
        }
        else
        {
            box.UVScale = _uvScale;
        }

        box.Update();
    }

    protected override void ClearMeshData()
    {
        box = null;
    }

    public void CreateBoxCollider()
    {
        var collider = Slot.AttachComponent<BoxCollider>();
        collider.Size.CreateDrive(() => Size.Value);
    }
}
