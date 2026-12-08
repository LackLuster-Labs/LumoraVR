// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class RoundedQuadMesh : ProceduralMesh
{
    public readonly Sync<floatQ> Rotation;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> Size;

    // metres, clamped to half the short side so the arcs can't cross
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> CornerRadius;

    // negative follows CornerRadius which is the default, set it and the two bottom corners use this radius -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BottomCornerRadius;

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
    private float _bottomCornerRadius;
    private int _cornerSegments;
    private float2 _uvScale;
    private float2 _uvOffset;
    private bool _dualSided;
    private bool _useColors;
    private color _ulColor, _urColor, _llColor, _lrColor;

    public RoundedQuadMesh()
    {
        Rotation = new Sync<floatQ>(this, floatQ.Identity);
        Size = new Sync<float2>(this, float2.One);
        CornerRadius = new Sync<float>(this, 0.1f);
        BottomCornerRadius = new Sync<float>(this, -1f);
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
        SubscribeToChanges(BottomCornerRadius);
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

    // radius after the clamp, read this not CornerRadius for the corner actually on screen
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
        _bottomCornerRadius = BottomCornerRadius.Value;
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
        // only segment count and sidedness change topology, size, radius and colour write into the existing buffers
        bool rebuild = _rect != null
            && (_rect.CornerSegments != _cornerSegments || _rect.DualSided != _dualSided);
        meshChanges[MeshChanges.Part.Geometry] = _rect == null || rebuild;

        if (_rect == null || rebuild)
        {
            if (_rect != null)
                mesh.Clear();

            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _rect = new PhosRoundedRect(submesh, _cornerSegments, ring: false, dualSided: _dualSided);
        }

        _rect.Rotation = _rotation;
        _rect.Size = _size;
        _rect.CornerRadius = _cornerRadius;
        _rect.BottomCornerRadius = _bottomCornerRadius;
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
