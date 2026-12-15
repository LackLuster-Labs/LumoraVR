// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Assets;

[ComponentCategory("Assets/Textures")]
public sealed class RenderTextureProvider : DynamicAssetProvider<RenderTexture>
{
    // pixels, one int2 so a button, per-user choice or script sets both at once
    public readonly Sync<int2> Size;
    public readonly Sync<int> CullMask;
    public readonly Sync<color> ClearColor;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> CameraPosition;
    public readonly Sync<floatQ> CameraRotation;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> OrthographicSize;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Slot);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Slot);

    public RenderTextureProvider()
    {
        Size = new Sync<int2>(this, new int2(1024, 1024));
        CullMask = new Sync<int>(this, 0);
        ClearColor = new Sync<color>(this, new color(0f, 0f, 0f, 0f));
        CameraPosition = new Sync<float3>(this, float3.Zero);
        CameraRotation = new Sync<floatQ>(this, floatQ.Identity);
        OrthographicSize = new Sync<float>(this, 1f);
    }

    public int Width => Size.Value.x;

    public int Height => Size.Value.y;

    // old saves carry Width and Height instead of Size -xlinka
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (node is not DataTreeDictionary saved || saved.TryGetNode("Size") != null)
            return;
        int width = Stored(saved, "Width") ?? Size.Value.x;
        int height = Stored(saved, "Height") ?? Size.Value.y;
        Size.Value = new int2(width, height);
    }

    private static int? Stored(DataTreeDictionary saved, string member)
    {
        try
        {
            return saved.TryGetNode(member) is DataTreeValue { IsNull: false } leaf ? leaf.Extract<int>() : null;
        }
        catch
        {
            return null;
        }
    }

    protected override void OnAssetCreated(RenderTexture asset) { }

    protected override void UpdateAsset(RenderTexture asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        var size = Size.Value;
        asset.Configure(
            size.x,
            size.y,
            CullMask.Value,
            ClearColor.Value,
            CameraPosition.Value,
            CameraRotation.Value,
            OrthographicSize.Value);
    }

    // for a draw requested right after a change, the fields otherwise only apply in the next asset update
    public void ApplyNow()
    {
        if (Asset is { } asset)
            UpdateAsset(asset);
    }

    protected override void OnAssetCleared() { }
}
