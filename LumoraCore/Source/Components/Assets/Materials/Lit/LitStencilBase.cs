// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// godot gives us one bloody stencil reference and no masks so fold read/write masks into the stored values
// stencil tests need the transparent pass even with full alpha and depth writes - xlinka
public abstract class LitStencilBase : MaterialProvider, ICommonMaterial
{
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;
    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    [OldName("ColorMask")]
    public readonly Sync<ColorMask> ColorWriteMask;
    [OldName("StencilComparison")]
    public readonly Sync<StencilComparison> StencilCompare;
    [OldName("StencilOperation")]
    public readonly Sync<StencilOperation> StencilAction;
    [OldName("StencilID")]
    public readonly Sync<byte> StencilReference;
    public readonly Sync<byte> StencilWriteMask;
    public readonly Sync<byte> StencilReadMask;

    // package value only, the shader has no depth bias
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    public readonly Sync<int> RenderQueue;

    public readonly Sync<Culling> Culling;

    private (bool Specular, ColorMask Mask, StencilComparison Comparison, StencilOperation Operation, byte Id, byte Write, byte Read, Culling Culling, bool Biased) _sourceKey;
    private string? _source;

    protected override MaterialType MaterialType => MaterialType.LitStencil;

    protected abstract bool Specular { get; }

    public colorHDR Color
    {
        get => BaseColor.Value;
        set => BaseColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTexture.Target;
        set => BaseTexture.Target = value;
    }

    protected LitStencilBase()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        OcclusionTexture = new AssetRef<TextureAsset>(this);

        ColorWriteMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilCompare = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilAction = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilReference = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var key = (Specular, ColorWriteMask.Value, StencilCompare.Value, StencilAction.Value,
            StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f);
        if (_source == null || key != _sourceKey)
        {
            _sourceKey = key;
            _source = BuildSource(key.Specular, key.Item2, key.Item3, key.Item4, key.Item5, key.Item6, key.Item7, key.Item8, key.Item9);
        }
        asset.SetCustomShaderSource(_source);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);

        UpdateWorkflow(asset);
    }

    protected abstract void UpdateWorkflow(MaterialAsset asset);

    internal static string BuildSource(bool specular, ColorMask colorMask, StencilComparison comparison,
        StencilOperation operation, byte id, byte writeMask, byte readMask, Culling culling, bool depthOffset = false)
    {
        bool never = comparison == Assets.StencilComparison.Never;
        bool enabled = !never && comparison != Assets.StencilComparison.Disabled;
        bool read = enabled && comparison != Assets.StencilComparison.Always;
        bool write = enabled && operation != Assets.StencilOperation.Keep;
        bool hidden = (colorMask & Assets.ColorMask.RGB) == Assets.ColorMask.None;
        bool transparent = read || hidden;

        var sb = new System.Text.StringBuilder(256);
        sb.Append("shader_type spatial;\n");
        sb.Append("render_mode blend_mix, ").Append(RenderModeText.Cull(culling))
            .Append(transparent ? ", depth_draw_always;\n" : ";\n");

        if (read || write)
        {
            int reference = read ? id & readMask : StoredValue(operation, id) & writeMask;
            sb.Append("stencil_mode ");
            if (read)
                sb.Append("read, ");
            if (write)
                sb.Append("write, ");
            sb.Append(CompareMode(comparison)).Append(", ").Append(reference).Append(";\n");
        }

        sb.Append("#define PBS_STENCIL\n");
        if (transparent)
            sb.Append("#define TRANSPARENT_PASS\n");
        if (hidden)
            sb.Append("#define PBS_STENCIL_HIDDEN\n");
        if (never)
            sb.Append("#define PBS_STENCIL_NEVER\n");
        if (specular)
            sb.Append("#define PBS_SPECULAR\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/PBS_Effect_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    // value an operation leaves in a cleared buffer
    private static int StoredValue(StencilOperation operation, byte id) => operation switch
    {
        Assets.StencilOperation.Zero => 0,
        Assets.StencilOperation.IncrementSaturate or Assets.StencilOperation.IncrementWrap => 1,
        Assets.StencilOperation.DecrementSaturate => 0,
        Assets.StencilOperation.DecrementWrap or Assets.StencilOperation.Invert => 255,
        _ => id
    };

    private static string CompareMode(StencilComparison comparison) => comparison switch
    {
        Assets.StencilComparison.Less => "compare_less",
        Assets.StencilComparison.Equal => "compare_equal",
        Assets.StencilComparison.LessOrEqual => "compare_less_or_equal",
        Assets.StencilComparison.Greater => "compare_greater",
        Assets.StencilComparison.NotEqual => "compare_not_equal",
        Assets.StencilComparison.GreaterOrEqual => "compare_greater_or_equal",
        _ => "compare_always"
    };
}
