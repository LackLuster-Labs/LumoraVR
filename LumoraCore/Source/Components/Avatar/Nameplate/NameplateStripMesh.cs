// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Avatar;

// the group strip's backing, solid in the middle and fading to nothing at both ends. the fade rides the vertex alpha so
// the plain plate material and the banner picture both fade the same way, one draw, no shader -xlinka
[ComponentCategory("Hidden")]
public sealed class NameplateStripMesh : ProceduralMesh
{
    public readonly Sync<float2> Size;
    // share of the width each end takes to fade out
    public readonly Sync<float> Fade;
    public readonly Sync<color> Color;

    private PhosQuad? _left;
    private PhosQuad? _middle;
    private PhosQuad? _right;
    private float2 _size;
    private float _fade;
    private color _color;

    public NameplateStripMesh()
    {
        Size = new Sync<float2>(this, new float2(1f, 0.25f));
        Fade = new Sync<float>(this, 0.22f);
        Color = new Sync<color>(this, color.White);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Size);
        SubscribeToChanges(Fade);
        SubscribeToChanges(Color);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _size = Size.Value;
        _fade = Fade.Value;
        _color = Color.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        meshChanges[MeshChanges.Part.Geometry] = _left == null;
        if (_left == null || _middle == null || _right == null)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _left = new PhosQuad(submesh);
            _middle = new PhosQuad(submesh);
            _right = new PhosQuad(submesh);
        }

        float width = System.MathF.Max(_size.x, 1e-5f);
        float end = System.Math.Clamp(_fade, 0f, 0.5f) * width;
        float u = end / width;
        var clear = new color(_color.r, _color.g, _color.b, 0f);
        Place(_left, -width * 0.5f + end * 0.5f, end, 0f, u, clear, _color);
        Place(_middle, 0f, width - end * 2f, u, 1f - u, _color, _color);
        Place(_right, width * 0.5f - end * 0.5f, end, 1f - u, 1f, _color, clear);
    }

    private void Place(PhosQuad quad, float x, float width, float u0, float u1, in color left, in color right)
    {
        quad.Position = new float3(x, 0f, 0f);
        quad.Size = new float2(System.MathF.Max(width, 1e-6f), _size.y);
        quad.UVScale = new float2(u1 - u0, 1f);
        quad.UVOffset = new float2(u0, 0f);
        quad.UseColors = true;
        quad.UpperLeftColor = left;
        quad.LowerLeftColor = left;
        quad.UpperRightColor = right;
        quad.LowerRightColor = right;
        quad.Update();
    }

    protected override void ClearMeshData()
    {
        _left = null;
        _middle = null;
        _right = null;
    }
}
