// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Volume")]
public class VolumeTextureMaterial : MaterialProvider
{
    public const int MaxPlanes = 4;

    [OldName("Volume")]
    public readonly AssetRef<TextureAsset> VolumeTexture;
    public readonly Sync<VolumeDisplayMode> DisplayMode;
    [Range(0.001f, 0.1f, "0.000")]
    [OldName("StepSize")]
    public readonly Sync<float> RayStep;
    [Range(0.01f, 6f, "0.00")]
    public readonly Sync<float> Gain;
    [Range(0.01f, 6f, "0.00")]
    public readonly Sync<float> Exponent;
    [Range(0f, 1.5f, "0.00")]
    [OldName("AccumulationCutoff")]
    public readonly Sync<float> StopAtOpacity;
    [Range(0f, 1f, "0.00")]
    [OldName("HitThreshold")]
    public readonly Sync<float> SurfaceThreshold;
    [Range(0f, 1f, "0.00")]
    [OldName("InputRange")]
    public readonly Sync<float> ValueRange;
    [Range(0f, 1f, "0.00")]
    [OldName("InputOffset")]
    public readonly Sync<float> ValueOffset;
    [OldName("UseAlphaChannel")]
    public readonly Sync<bool> ReadAlpha;

    [OldName("Slices")]
    public readonly SyncList<VolumeSlicePlane> CutPlanes;
    public readonly SyncList<VolumeHighlight> Highlights;

    public readonly Sync<BlendMode> BlendMode;
    // -1 = draws with the transparents
    public readonly Sync<int> RenderQueue;

    private static readonly string[] SliceNames = { "Slice0", "Slice1", "Slice2", "Slice3" };
    private static readonly string[] HighlightNames = { "Highlight0", "Highlight1", "Highlight2", "Highlight3" };
    private static readonly string[] HighlightColorNames = { "HighlightColor0", "HighlightColor1", "HighlightColor2", "HighlightColor3" };

    private BlendMode? _blend;
    private string? _source;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public VolumeTextureMaterial()
    {
        VolumeTexture = new AssetRef<TextureAsset>(this);
        DisplayMode = new Sync<VolumeDisplayMode>(this, VolumeDisplayMode.Additive);
        RayStep = new Sync<float>(this, 0.01f);
        Gain = new Sync<float>(this, 1f);
        Exponent = new Sync<float>(this, 1f);
        StopAtOpacity = new Sync<float>(this, 1f);
        SurfaceThreshold = new Sync<float>(this, 0.5f);
        ValueRange = new Sync<float>(this, 1f);
        ValueOffset = new Sync<float>(this, 0.5f);
        ReadAlpha = new Sync<bool>(this, false);

        CutPlanes = new SyncList<VolumeSlicePlane>();
        Highlights = new SyncList<VolumeHighlight>();

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Additive);
        RenderQueue = new Sync<int>(this, -1);

        CutPlanes.ElementsAdded += OnSlicesAdded;
        CutPlanes.ElementsRemoving += OnSlicesRemoving;
        CutPlanes.ElementsRemoved += (_, _, _) => PlanesChanged();
        Highlights.ElementsAdded += OnHighlightsAdded;
        Highlights.ElementsRemoving += OnHighlightsRemoving;
        Highlights.ElementsRemoved += (_, _, _) => PlanesChanged();
    }

    // a list doesn't trigger a change pass on its component, so planes call this
    // same once-a-frame pass as the material's fields, a driven plane moves every frame
    internal void PlanesChanged() => NotifyChanged();

    private void OnSlicesAdded(SyncElementList<VolumeSlicePlane> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            if (list[i] is { } plane)
                plane.Owner = this;
        }
        PlanesChanged();
    }

    private void OnSlicesRemoving(SyncElementList<VolumeSlicePlane> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            if (list[i] is { } plane)
                plane.Owner = null;
        }
    }

    private void OnHighlightsAdded(SyncElementList<VolumeHighlight> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            if (list[i] is { } highlight)
                highlight.Owner = this;
        }
        PlanesChanged();
    }

    private void OnHighlightsRemoving(SyncElementList<VolumeHighlight> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            if (list[i] is { } highlight)
                highlight.Owner = null;
        }
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var blend = BlendMode.Value;
        if (_blend != blend)
        {
            _blend = blend;
            _source = blend == Assets.BlendMode.Additive ? null : Source(blend);
        }
        SpecialMaterialSource.Wear(asset, _source, "res://Shaders/Mat_VolumeTexture.gdshader");
        asset.SetBlendMode(blend);
        asset.SetFloat("RenderQueue", RenderQueue.Value < 0 ? 3000 : RenderQueue.Value);

        asset.SetTexture("VolumeTexture", VolumeTexture.Asset);
        asset.SetInt("DisplayMode", (int)DisplayMode.Value);
        asset.SetFloat("StepSize", RayStep.Value);
        asset.SetFloat("Gain", Gain.Value);
        asset.SetFloat("Exponent", Exponent.Value);
        asset.SetFloat("AccumulationCutoff", StopAtOpacity.Value);
        asset.SetFloat("HitThreshold", SurfaceThreshold.Value);
        asset.SetBool("UseAlphaChannel", ReadAlpha.Value);

        float half = ValueRange.Value * 0.5f;
        asset.SetFloat("LowClip", System.Math.Clamp(ValueOffset.Value - half, 0f, 1f));
        asset.SetFloat("HighClip", System.Math.Clamp(ValueOffset.Value + half, 0f, 1f));

        int slices = System.Math.Min(CutPlanes.Count, MaxPlanes);
        asset.SetInt("SliceCount", slices);
        for (int i = 0; i < MaxPlanes; i++)
            asset.SetFloat4(SliceNames[i], i < slices && CutPlanes[i] is { } plane ? plane.Plane : float4.Zero);

        int highlights = System.Math.Min(Highlights.Count, MaxPlanes);
        asset.SetInt("HighlightCount", highlights);
        for (int i = 0; i < MaxPlanes; i++)
        {
            var highlight = i < highlights ? Highlights[i] : null;
            asset.SetFloat4(HighlightNames[i], highlight != null ? highlight.Plane : float4.Zero);
            asset.SetColor(HighlightColorNames[i], highlight != null ? highlight.Color.Value : colorHDR.White);
        }
        asset.SetFloat4("HighlightRanges", new float4(RangeAt(0, highlights), RangeAt(1, highlights),
            RangeAt(2, highlights), RangeAt(3, highlights)));
    }

    private float RangeAt(int index, int count) => index < count && Highlights[index] is { } highlight ? highlight.Range.Value : 0f;

    // blend is the only variant, the march always draws back faces with no depth test or write
    private static string Source(BlendMode blend)
        => "shader_type spatial;\nrender_mode unshaded, fog_disabled, "
           + (blend == Assets.BlendMode.Multiply ? "blend_mul" : "blend_mix")
           + ", cull_front, depth_draw_never, depth_test_disabled;\n"
           + "#include \"res://Shaders/VolumeTexture_Core.gdshaderinc\"\n";
}
