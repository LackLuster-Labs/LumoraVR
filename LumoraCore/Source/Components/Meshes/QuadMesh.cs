// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class QuadMesh : ProceduralMesh
{
    public readonly Sync<floatQ> Rotation;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> Size;

    public readonly Sync<float2> UVScale;

    [OldName("ScaleUVWithSize")]
    public readonly Sync<bool> UVPerMetre;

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

    private PhosQuad? quad;
    private PhosQuad? otherSide;

    private floatQ _rotation;
    private float2 _size;
    private float2 _uvScale;
    private bool _scaleUVWithSize;
    private float2 _uvOffset;
    private bool _dualSided;
    private bool _useColors;
    private color _ulColor, _urColor, _llColor, _lrColor;

    public QuadMesh()
    {
        Rotation = new Sync<floatQ>(this, floatQ.Identity);
        Size = new Sync<float2>(this, float2.One);
        UVScale = new Sync<float2>(this, float2.One);
        UVPerMetre = new Sync<bool>(this, false);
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
        SubscribeToChanges(UVScale);
        SubscribeToChanges(UVPerMetre);
        SubscribeToChanges(UVOffset);
        SubscribeToChanges(DoubleSided);
        SubscribeToChanges(UseCornerColors);
        SubscribeToChanges(TopLeftColor);
        SubscribeToChanges(TopRightColor);
        SubscribeToChanges(BottomLeftColor);
        SubscribeToChanges(BottomRightColor);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        // copy sync values to locals, thread-safe
        _rotation = Rotation.Value;
        _size = Size.Value;
        _uvScale = UVScale.Value;
        _scaleUVWithSize = UVPerMetre.Value;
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
        bool geometryChanged = false;

        if (quad == null)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            quad = new PhosQuad(submesh);
            geometryChanged = true;
        }

        // color mode changes the vertex data
        if (quad.UseColors != _useColors)
        {
            quad.UseColors = _useColors;
            geometryChanged = true;
        }

        quad.Size = _size;
        quad.Rotation = _rotation;

        if (_scaleUVWithSize)
        {
            quad.UVScale = _uvScale * _size;
        }
        else
        {
            quad.UVScale = _uvScale;
        }

        quad.UVOffset = _uvOffset;

        quad.UpperLeftColor = _ulColor;
        quad.UpperRightColor = _urColor;
        quad.LowerLeftColor = _llColor;
        quad.LowerRightColor = _lrColor;

        quad.Update();

        if (_dualSided)
        {
            if (otherSide == null)
            {
                var submesh = new PhosTriangleSubmesh(mesh);
                mesh.Submeshes.Add(submesh);
                otherSide = new PhosQuad(submesh);
                geometryChanged = true;
            }

            if (otherSide.UseColors != _useColors)
            {
                otherSide.UseColors = _useColors;
                geometryChanged = true;
            }

            otherSide.Size = _size;

            otherSide.Rotation = _rotation * floatQ.AxisAngleRad(float3.Up, MathF.PI);

            if (_scaleUVWithSize)
            {
                otherSide.UVScale = _uvScale * _size;
            }
            else
            {
                otherSide.UVScale = _uvScale;
            }

            otherSide.UVOffset = _uvOffset;

            otherSide.UpperLeftColor = _ulColor;
            otherSide.UpperRightColor = _urColor;
            otherSide.LowerLeftColor = _llColor;
            otherSide.LowerRightColor = _lrColor;

            otherSide.Update();
        }
        else if (otherSide != null)
        {
            // dual sided off, removing the back sides vertices bumps the vertex version which kills the front quads
            // handles too and its next update throws, for fucks sake
            // so rebuild the front alone -xlinka
            mesh.Clear();
            quad = null;
            otherSide = null;
            UpdateMeshData(mesh);
            return;
        }

        meshChanges[MeshChanges.Part.Geometry] = geometryChanged;
    }

    protected override void ClearMeshData()
    {
        quad = null;
        otherSide = null;
    }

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

    public float3 Facing
    {
        get
        {
            floatQ q = Rotation.Value;
            return q * float3.Backward;
        }
        set
        {
            Rotation.Value = floatQ.LookRotation(-value, float3.Up);
        }
    }
}
