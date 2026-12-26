// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Effects")]
public class MeshDebugMaterial : MaterialProvider
{
    [OldName("Visualize")]
    public readonly Sync<MeshDebugData> Show;
    [OldName("Normalize")]
    public readonly Sync<bool> NormalizeRange;
    public readonly Sync<float> Scale;
    public readonly Sync<float3> Offset;
    // -1 = default
    public readonly Sync<int> RenderQueue;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public MeshDebugMaterial()
    {
        Show = new Sync<MeshDebugData>(this, MeshDebugData.Normals);
        NormalizeRange = new Sync<bool>(this, false);
        Scale = new Sync<float>(this, 1f);
        Offset = new Sync<float3>(this, float3.Zero);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetCustomShader("res://Shaders/Mat_MeshDebug.gdshader");
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetInt("Visualize", (int)Show.Value);
        asset.SetBool("NormalizeData", NormalizeRange.Value);
        asset.SetFloat("DataScale", Scale.Value);
        asset.SetFloat3("DataOffset", Offset.Value);
    }
}
