// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// Poiyomi Fake Shadow, the mesh again in one colour pushed away from the sun where the stencil test passes - xlinka
[ComponentCategory("Assets/Materials/Toon")]
public class PoiyomiFakeShadowMaterial : MaterialProvider, ICommonMaterial
{
    // AlphaTest+55, the package shaders own queue
    public const int DefaultQueue = 2505;

    private const string Include = "res://Shaders/Poiyomi/PoiyomiFakeShadow.gdshaderinc";

    [Group("Fake Shadow")]
    public readonly Sync<colorHDR> ShadowColor;

    [Group("Fake Shadow")]
    public readonly AssetRef<TextureAsset> ShadowTexture;

    // tiling, offset and panning as the package saved them, v up from the bottom
    [Group("Fake Shadow")]
    public readonly Sync<float2> Tiling;

    [Group("Fake Shadow")]
    public readonly Sync<float2> TilingOffset;

    // texture units a second
    [Group("Fake Shadow")]
    public readonly Sync<float2> Panning;

    // metres pushed away from the light
    [Group("Fake Shadow")]
    [Range(0f, 0.2f, "0.000")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ShadowDistance;

    // object space, tips the light direction before the push
    [Group("Fake Shadow")]
    public readonly Sync<float3> DirectionBias;

    // on the copy only slides across the screen and keeps its depth, off moves it in the world
    [Group("Fake Shadow")]
    public readonly Sync<bool> KeepDepth;

    // on the sun weighs by its colours luminance as lilToon does, off by its direction dotted with luminance weights as Poiyomi does
    [Group("Fake Shadow")]
    public readonly Sync<bool> WeighSunByColour;

    [Group("Stencil")]
    public readonly Sync<byte> StencilReference;

    [Group("Stencil")]
    public readonly Sync<byte> StencilReadMask;

    [Group("Stencil")]
    public readonly Sync<byte> StencilWriteMask;

    [Group("Stencil")]
    public readonly Sync<StencilComparison> StencilCompare;

    [Group("Stencil")]
    public readonly Sync<StencilOperation> StencilPass;

    // package value only, godot has no op for a failed stencil test
    [Group("Stencil")]
    public readonly Sync<StencilOperation> StencilFail;

    [Group("Stencil")]
    public readonly Sync<StencilOperation> StencilDepthFail;

    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    [Group("Rendering")]
    public readonly Sync<ZTest> DepthTest;

    [Group("Rendering")]
    public readonly Sync<bool> DepthWrite;

    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;

    // -1 = DefaultQueue
    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    private (BlendMode, Culling, bool, ZTest, StencilComparison, StencilOperation, StencilOperation, byte, byte, byte, bool) _sourceKey;
    private string? _source;
    private float3 _pushedToward;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public colorHDR Color
    {
        get => ShadowColor.Value;
        set => ShadowColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => ShadowTexture.Target;
        set => ShadowTexture.Target = value;
    }

    public PoiyomiFakeShadowMaterial()
    {
        ShadowColor = new Sync<colorHDR>(this, new colorHDR(0.85f, 0.65f, 0.7f, 1f));
        ShadowTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        Panning = new Sync<float2>(this, float2.Zero);
        ShadowDistance = new Sync<float>(this, 0.05f);
        DirectionBias = new Sync<float3>(this, float3.Zero);
        KeepDepth = new Sync<bool>(this, false);
        WeighSunByColour = new Sync<bool>(this, false);

        StencilReference = new Sync<byte>(this, 51);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilCompare = new Sync<StencilComparison>(this, Assets.StencilComparison.Equal);
        StencilPass = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilFail = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilDepthFail = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);

        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        DepthWrite = new Sync<bool>(this, true);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var key = (BlendMode.Value, Culling.Value, DepthWrite.Value, DepthTest.Value, StencilCompare.Value, StencilPass.Value,
            StencilDepthFail.Value, StencilReference.Value, StencilReadMask.Value, StencilWriteMask.Value, KeepDepth.Value);
        if (_source == null || key != _sourceKey)
        {
            _sourceKey = key;
            _source = BuildSource(key.Item1, key.Item2, key.Item3, key.Item4, key.Item5, key.Item6, key.Item7, key.Item8, key.Item9, key.Item10, key.Item11);
        }
        asset.SetCustomShaderSource(_source);
        asset.SetInt("RenderQueue", RenderQueue.Value >= 0 ? RenderQueue.Value : DefaultQueue);

        asset.SetColor("ShadowColor", ShadowColor.Value);
        asset.SetTexture("ShadowTexture", ShadowTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetFloat2("TexturePan", Panning.Value);
        asset.SetFloat("ShadowDistance", ShadowDistance.Value);
        asset.SetFloat3("DirectionBias", DirectionBias.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);

        _pushedToward = Toward();
        asset.SetFloat3("LightDirection", _pushedToward);
    }

    // sun and sky change without touching this material, the direction is read each update and pushed when it moves
    public override void OnUpdate(float delta)
    {
        var asset = Asset;
        if (asset == null || AssetReferenceCount == 0)
            return;
        var toward = Toward();
        if (toward == _pushedToward)
            return;
        _pushedToward = toward;
        asset.SetFloat3("LightDirection", toward);
        asset.ApplyStagedNow("LightDirection");
    }

    // weighted sun plus ambient lean plus a nudge up as each shader adds them, zero with neither so the shader falls back
    // Poiyomi sums channels times 0.333, lilToon times 0.333333, both nudge in package axes where X runs the other way
    private float3 Toward()
    {
        var ambient = AmbientDirection.Lean(World);
        bool sun = MainLight.TryToward(World, out var toward, out float strength);
        if (!sun && ambient == float3.Zero)
            return float3.Zero;
        bool byColour = WeighSunByColour.Value;
        var sum = byColour ? ambient * 0.999999f + new float3(-0.001f, 0.002f, 0.001f) : ambient * 0.999f + new float3(0f, 0.001f, 0f);
        if (sun)
            sum += toward * (byColour ? strength : PoiyomiWeight(toward));
        float length = sum.Length;
        return length > 1e-6f ? sum / length : float3.Zero;
    }

    // Poiyomi dots the light direction itself with the luminance weights, negative with the sun below the horizon
    internal static float PoiyomiWeight(float3 toward) => -0.299f * toward.x + 0.587f * toward.y + 0.114f * toward.z;

    internal static string BuildSource(BlendMode blend, Culling culling, bool depthWrite, ZTest depthTest,
        StencilComparison compare, StencilOperation pass, StencilOperation depthFail, byte reference, byte readMask, byte writeMask,
        bool keepDepth = false)
    {
        var sb = new StringBuilder(320);
        sb.Append("shader_type spatial;\n");
        sb.Append("render_mode ").Append(RenderModeText.Blend(blend))
            .Append(", ").Append(RenderModeText.Cull(MaterialAsset.Resolve(culling, blend)))
            .Append(depthWrite ? ", depth_draw_always" : ", depth_draw_never");
        var test = RenderModeText.DepthTest(depthTest);
        if (test.Length > 0)
            sb.Append(", ").Append(test);
        sb.Append(";\n");

        bool never = depthTest == ZTest.Never || compare == StencilComparison.Never;
        if (!never)
            sb.Append(Stencil(compare, pass, depthFail, reference, readMask, writeMask));
        // tells the hook it already draws in the alpha pass so no lifted copy gets built for a queue past 2500
        sb.Append("#define TRANSPARENT_PASS\n");
        if (blend is Assets.BlendMode.Alpha or Assets.BlendMode.Transparent or Assets.BlendMode.Additive)
            sb.Append("#define FAKE_SHADOW_KEEPS_ALPHA\n");
        if (never)
            sb.Append("#define FAKE_SHADOW_NEVER\n");
        if (keepDepth)
            sb.Append("#define FAKE_SHADOW_KEEP_DEPTH\n");
        sb.Append("#include \"").Append(Include).Append("\"\n");
        return sb.ToString();
    }

    // godot has one value for test and write and no masks so the masks fold in, a depth fail op storing another is dropped
    internal static string Stencil(StencilComparison compare, StencilOperation pass, StencilOperation depthFail,
        byte reference, byte readMask, byte writeMask)
    {
        if (compare is StencilComparison.Disabled or StencilComparison.Never)
            return string.Empty;
        bool read = compare != StencilComparison.Always;
        bool write = pass != StencilOperation.Keep;
        bool writeFail = depthFail != StencilOperation.Keep && (!write || Stored(depthFail, reference) == Stored(pass, reference));
        if (!read && !write && !writeFail)
            return string.Empty;
        int value = read ? reference & readMask : Stored(write ? pass : depthFail, reference) & writeMask;
        var flags = new List<string>(3);
        if (read)
            flags.Add("read");
        if (write)
            flags.Add("write");
        if (writeFail)
            flags.Add("write_depth_fail");
        return "stencil_mode " + string.Join(", ", flags) + ", " + Compare(compare) + ", "
            + value.ToString(CultureInfo.InvariantCulture) + ";\n";
    }

    // what an op leaves in a cleared buffer
    private static int Stored(StencilOperation operation, byte reference) => operation switch
    {
        StencilOperation.Zero or StencilOperation.DecrementSaturate => 0,
        StencilOperation.IncrementSaturate or StencilOperation.IncrementWrap => 1,
        StencilOperation.DecrementWrap or StencilOperation.Invert => 255,
        _ => reference
    };

    private static string Compare(StencilComparison compare) => compare switch
    {
        StencilComparison.Less => "compare_less",
        StencilComparison.Equal => "compare_equal",
        StencilComparison.LessOrEqual => "compare_less_or_equal",
        StencilComparison.Greater => "compare_greater",
        StencilComparison.NotEqual => "compare_not_equal",
        StencilComparison.GreaterOrEqual => "compare_greater_or_equal",
        _ => "compare_always"
    };
}
