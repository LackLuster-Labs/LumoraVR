// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class RoundedQuadRingMesh : ProceduralMesh
{
    public readonly Sync<floatQ> Rotation;

    // inner rect, the hole the band goes around
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> Size;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> CornerRadius;

    // band width in metres, outward from Size
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> RimWidth;

    [Range(1f, PhosRoundedRect.MaxCornerSegments, "0")]
    public readonly Sync<int> CornerSegments;

    public readonly Sync<float2> UVScale;

    public readonly Sync<float2> UVOffset;

    [OldName("DualSided")]
    public readonly Sync<bool> DoubleSided;

    [OldName("UseVertexColors")]
    public readonly Sync<bool> UseCornerColors;

    [OldName("UpperLeftColor")]
    public readonly Sync<color> TopLeftColor;

    [OldName("UpperRightColor")]
    public readonly Sync<color> TopRightColor;

    [OldName("LowerLeftColor")]
    public readonly Sync<color> BottomLeftColor;

    [OldName("LowerRightColor")]
    public readonly Sync<color> BottomRightColor;

    private PhosRoundedRect? _rect;
    private floatQ _rotation;
    private float2 _size;
    private float _cornerRadius;
    private float _rimWidth;
    private int _cornerSegments;
    private float2 _uvScale;
    private float2 _uvOffset;
    private bool _dualSided;
    private bool _useColors;
    private color _ulColor, _urColor, _llColor, _lrColor;

    public RoundedQuadRingMesh()
    {
        Rotation = new Sync<floatQ>(this, floatQ.Identity);
        Size = new Sync<float2>(this, float2.One);
        CornerRadius = new Sync<float>(this, 0.1f);
        RimWidth = new Sync<float>(this, 0.01f);
        CornerSegments = new Sync<int>(this, 6);
        UVScale = new Sync<float2>(this, float2.One);
        UVOffset = new Sync<float2>(this, float2.Zero);
        DoubleSided = new Sync<bool>(this, false);
        UseCornerColors = new Sync<bool>(this, true);
        TopLeftColor = new Sync<color>(this, color.White);
        TopRightColor = new Sync<color>(this, color.White);
        BottomLeftColor = new Sync<color>(this, color.White);
        BottomRightColor = new Sync<color>(this, color.White);
    }

    public override void OnAwake()
    {
        base.OnAwake();

        SubscribeToChanges(Rotation);
        SubscribeToChanges(Size);
        SubscribeToChanges(CornerRadius);
        SubscribeToChanges(RimWidth);
        SubscribeToChanges(CornerSegments);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(UVOffset);
        SubscribeToChanges(DoubleSided);
        SubscribeToChanges(UseCornerColors);
        SubscribeToChanges(TopLeftColor);
        SubscribeToChanges(TopRightColor);
        SubscribeToChanges(BottomLeftColor);
        SubscribeToChanges(BottomRightColor);
    }

    public float EffectiveCornerRadius => PhosRoundedRect.ClampRadius(Size.Value, CornerRadius.Value);

    public color Color
    {
        get => TopLeftColor.Value;
        set
        {
            TopLeftColor.Value = value;
            TopRightColor.Value = value;
            BottomLeftColor.Value = value;
            BottomRightColor.Value = value;
        }
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _rotation = Rotation.Value;
        _size = Size.Value;
        _cornerRadius = CornerRadius.Value;
        _rimWidth = RimWidth.Value;
        _cornerSegments = System.Math.Clamp(CornerSegments.Value, 1, PhosRoundedRect.MaxCornerSegments);
        _uvScale = UVScale.Value;
        _uvOffset = UVOffset.Value;
        _dualSided = DoubleSided.Value;
        _useColors = UseCornerColors.Value;
        _ulColor = TopLeftColor.Value;
        _urColor = TopRightColor.Value;
        _llColor = BottomLeftColor.Value;
        _lrColor = BottomRightColor.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool rebuild = _rect != null
            && (_rect.CornerSegments != _cornerSegments || _rect.DualSided != _dualSided);
        meshChanges[MeshChanges.Part.Geometry] = _rect == null || rebuild;

        if (_rect == null || rebuild)
        {
            if (_rect != null)
                mesh.Clear();

            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _rect = new PhosRoundedRect(submesh, _cornerSegments, ring: true, dualSided: _dualSided);
        }

        _rect.Rotation = _rotation;
        _rect.Size = _size;
        _rect.CornerRadius = _cornerRadius;
        _rect.RimWidth = _rimWidth;
        _rect.UVScale = _uvScale;
        _rect.UVOffset = _uvOffset;
        _rect.UseColors = _useColors;
        _rect.UpperLeftColor = _ulColor;
        _rect.UpperRightColor = _urColor;
        _rect.LowerLeftColor = _llColor;
        _rect.LowerRightColor = _lrColor;
        _rect.Update();
    }

    protected override void ClearMeshData()
    {
        _rect = null;
    }
}
