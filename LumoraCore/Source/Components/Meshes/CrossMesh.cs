// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class CrossMesh : ProceduralMesh
{
    // end to end length of each bar
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Size;

    // bar thickness as a fraction of Size
    [OldName("BarRatio")]
    public readonly Sync<float> BarWidth;

    private PhosBox? _x, _y, _z;
    private float _size, _bar;

    public CrossMesh()
    {
        Size = new Sync<float>(this, 0.1f);
        BarWidth = new Sync<float>(this, 0.2f);
    }

    public float BarThickness => Size.Value * BarWidth.Value;

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Size);
        SubscribeToChanges(BarWidth);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _size = Size.Value;
        _bar = Size.Value * BarWidth.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        meshChanges[MeshChanges.Part.Geometry] = _x == null;
        if (_x == null)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _x = new PhosBox(submesh);
            _y = new PhosBox(submesh);
            _z = new PhosBox(submesh);
        }

        _x.Size = new float3(_size, _bar, _bar);
        _y!.Size = new float3(_bar, _size, _bar);
        _z!.Size = new float3(_bar, _bar, _size);
        _x.Update();
        _y.Update();
        _z.Update();
    }

    protected override void ClearMeshData()
    {
        _x = _y = _z = null;
    }
}
