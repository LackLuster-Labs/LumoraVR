// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// v1 sides start at +Z and V runs from the top edge. older saves keep their old seam and V through LegacyLayout in
// TypeMigrations, untick it for the corrected layout
[SaveTypeVersion(1)]
[ComponentCategory("Assets/Procedural Meshes")]
public class ConeMesh : ProceduralMesh
{

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> RadiusBase;

    // 0 = a point
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> RadiusTop;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    public readonly Sync<int> Segments;

    public readonly Sync<float2> UVScale;

    // off leaves both ends open
    public readonly Sync<bool> Caps;

    public readonly Sync<bool> FlatShading;

    // seam at +X and V counting up, how cones were saved before
    public readonly Sync<bool> LegacyLayout;

    private PhosCone? cone;
    private float _radiusBase;
    private float _radiusTop;
    private float _height;
    private int _segments;
    private float2 _uvScale;
    private bool _caps;
    private bool _flatShading;
    private bool _legacy;

    public ConeMesh()
    {
        RadiusBase = new Sync<float>(this, 0.5f);
        RadiusTop = new Sync<float>(this, 0f);
        Height = new Sync<float>(this, 1f);
        Segments = new Sync<int>(this, 32);
        UVScale = new Sync<float2>(this, new float2(1f, 1f));
        Caps = new Sync<bool>(this, true);
        FlatShading = new Sync<bool>(this, false);
        LegacyLayout = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(RadiusBase);
        SubscribeToChanges(RadiusTop);
        SubscribeToChanges(Height);
        SubscribeToChanges(Segments);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(Caps);
        SubscribeToChanges(FlatShading);
        SubscribeToChanges(LegacyLayout);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _radiusBase = RadiusBase.Value;
        _radiusTop = RadiusTop.Value;
        _height = Height.Value;
        _segments = System.Math.Max(3, Segments.Value);
        _uvScale = UVScale.Value;
        _caps = Caps.Value;
        _flatShading = FlatShading.Value;
        _legacy = LegacyLayout.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool segmentsChanged = cone != null && (cone.Segments != _segments || cone.Caps != _caps || cone.FlatShading != _flatShading
            || cone.LegacyLayout != _legacy);
        uploadHint[MeshUploadHint.Flag.Geometry] = cone == null || segmentsChanged;

        if (cone == null || segmentsChanged)
        {
            if (cone != null)
                mesh.Clear();

            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            cone = new PhosCone(submesh, _segments, _caps, _flatShading, _legacy);
        }

        cone.RadiusBase = _radiusBase;
        cone.RadiusTop = _radiusTop;
        cone.Height = _height;
        cone.UVScale = _uvScale;
        cone.Update();
    }

    protected override void ClearMeshData()
    {
        cone = null;
    }

    public void CreateConeCollider()
    {
        var collider = Slot.AttachComponent<ConeCollider>();
        collider.Radius.CreateDrive(() => RadiusBase.Value);
        collider.Height.CreateDrive(() => Height.Value);
    }
}
