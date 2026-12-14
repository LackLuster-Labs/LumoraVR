// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// local XY plane facing +Z, ribbon along Y with optional half-round caps
// Length is between the cap centres, outer extent is Length + Width with rounded caps
[ComponentCategory("Assets/Meshes")]
public class StripeMesh : ProceduralMesh
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Width;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Length;

    public readonly Sync<bool> RoundedEnds;

    // ignored when the ends are square
    [Range(2f, PhosStripe.MaxCapSegments, "0")]
    public readonly Sync<int> CapSegments;

    [OldName("DualSided")]
    public readonly Sync<bool> DoubleSided;

    public readonly Sync<float2> UVScale;

    private PhosStripe? _stripe;
    private float _width;
    private float _length;
    private int _capSegments;
    private bool _dualSided;
    private float2 _uvScale;

    public StripeMesh()
    {
        Width = new Sync<float>(this, 0.1f);
        Length = new Sync<float>(this, 1f);
        RoundedEnds = new Sync<bool>(this, true);
        CapSegments = new Sync<int>(this, 8);
        DoubleSided = new Sync<bool>(this, false);
        UVScale = new Sync<float2>(this, float2.One);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(Width);
        SubscribeToChanges(Length);
        SubscribeToChanges(RoundedEnds);
        SubscribeToChanges(CapSegments);
        SubscribeToChanges(DoubleSided);
        SubscribeToChanges(UVScale);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _width = Width.Value;
        _length = Length.Value;
        // a square end is the same fan with the arc collapsed to its two corners, one code path, only the cap
        // subdivision differs
        _capSegments = RoundedEnds.Value
            ? System.Math.Clamp(CapSegments.Value, 2, PhosStripe.MaxCapSegments)
            : 1;
        _dualSided = DoubleSided.Value;
        _uvScale = UVScale.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool rebuild = _stripe != null
            && (_stripe.CapSegments != _capSegments || _stripe.DualSided != _dualSided);
        meshChanges[MeshChanges.Part.Geometry] = _stripe == null || rebuild;

        if (_stripe == null || rebuild)
        {
            if (_stripe != null)
                mesh.Clear();

            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _stripe = new PhosStripe(submesh, _capSegments, _dualSided);
        }

        _stripe.Width = _width;
        _stripe.Length = _length;
        _stripe.UVScale = _uvScale;
        _stripe.Update();
    }

    protected override void ClearMeshData()
    {
        _stripe = null;
    }
}
