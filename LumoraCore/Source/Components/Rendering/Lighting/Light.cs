// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class Light : ImplementableComponent, IPrimaryColorSource, ICustomInspectorUI, IInspectorActionHandler
{
    public readonly Sync<LightType> Type = new();

    public readonly Sync<color> LightColor = new();

    public readonly Sync<float> Intensity = new();

    // Point and Spot only
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Range = new();

    // degrees, Spot only
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> SpotAngle = new();

    public readonly Sync<ShadowType> Shadows = new();

    // 0-1
    public readonly Sync<float> ShadowStrength = new();

    public readonly Sync<float> ShadowBias = new();

    // no shadow near plane or shadow map size of its own, Godot works both out per light and per view -xlinka
    public readonly Sync<float> ShadowNormalBias = new();

    // metres from the camera. every caster inside is drawn once per cascade. ignored by point and spot lights -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ShadowMaxDistance = new();

    public readonly Sync<ShadowSplitMode> ShadowSplits = new();

    // metres. 0 length turns the fade off (default). directional lights ignore it -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DistanceFadeBegin = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DistanceFadeLength = new();

    // metres from the viewer. 0 keeps the shadow as long as the light lives -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ShadowFadeDistance = new();

    // POINT AND SPOT ONLY. a cookie on a directional light is dropped with one log line
    // alpha masks, RGB tints -xlinka
    public readonly AssetRef<TextureAsset> Cookie = new();

    // Inverse = 1 / (1 + 25 (d / range)^2), what package lights were authored against. Window floods those rooms
    // white
    // directional lights ignore it -xlinka
    public readonly Sync<LightFalloff> Falloff = new();

    // light rotation relative to the slot. identity shines down the slot's -Z
    // content lights aimed along +Z get a half turn here so the slot and its children stay unturned -xlinka
    public readonly Sync<floatQ> RotationOffset = new();

    // SPOT ONLY. Rectangle drops the round edge, the light shines the cookies rectangle like a projector, or a plain
    // one with no cookie. the long side spans SpotAngle either way -xlinka
    public readonly Sync<LightCookieShape> CookieShape = new();

    // SPOT ONLY. width over height of the picture it throws, 16:9 is 1.78. 0 takes the cookies own shape
    public readonly Sync<float> CookieAspect = new();

    // 0..1 per axis, how much of the cones bounding square the picture covers. the long side is always 1
    public float2 CookieFrame
    {
        get
        {
            float aspect = CookieAspect.Value;
            if (!(aspect > 0f) || !float.IsFinite(aspect))
                aspect = Cookie.Target?.Asset is { FrameWidth: > 0, FrameHeight: > 0 } image
                    ? image.FrameWidth / (float)image.FrameHeight : 1f;
            aspect = System.Math.Clamp(aspect, 0.01f, 100f);
            return aspect >= 1f ? new float2(1f, 1f / aspect) : new float2(aspect, 1f);
        }
    }

    public override void OnInit()
    {
        base.OnInit();

        LightColor.Value        = new color(1f, 1f, 1f, 1f);
        Intensity.Value         = 1f;
        Range.Value             = 10f;
        SpotAngle.Value         = 60f;   // FULL cone, the hook halves it for godot
        Shadows.Value           = ShadowType.Hard;
        ShadowStrength.Value    = 1f;
        ShadowFadeDistance.Value = 0f;
        ShadowBias.Value        = DefaultShadowBias;
        ShadowNormalBias.Value  = DefaultShadowNormalBias;
        ShadowMaxDistance.Value = 40f;
        ShadowSplits.Value      = ShadowSplitMode.Two;
        DistanceFadeBegin.Value = 0f;
        DistanceFadeLength.Value = 0f;
        RotationOffset.Value    = floatQ.Identity;
        CookieAspect.Value      = 1f;
    }

    // normal bias in shadow-map texels along the surface normal, both in renderer units
    // two texels clears edge-on striping without lifting a box's shadow off the floor -xlinka
    public const float DefaultShadowBias = 0.1f;
    public const float DefaultShadowNormalBias = 2f;
    private const float OldShadowBias = 0.05f;
    private const float OldShadowNormalBias = 0.4f;

    public override void OnStart()
    {
        base.OnStart();
        MainLight.Track(this);
        // lights saved before the default change carry the old pair. only the untouched pair migrates,
        // a tuned light keeps its numbers -xlinka
        if (World?.IsAuthority == true
            && MathF.Abs(ShadowBias.Value - OldShadowBias) < 1e-6f
            && MathF.Abs(ShadowNormalBias.Value - OldShadowNormalBias) < 1e-6f)
        {
            ShadowBias.Value = DefaultShadowBias;
            ShadowNormalBias.Value = DefaultShadowNormalBias;
        }
    }

    public override void OnDestroy()
    {
        MainLight.Untrack(this);
        base.OnDestroy();
    }

    // set by the platform, it holds the shadow budget. null with no platform
    public Func<(LightShadowState State, int Budget)>? LocalShadow { get; set; }

    // DIAGNOSTICS
    public void BuildInspectorBody(UIBuilder ui)
    {
        var first = DescribeShadow();
        var text = InspectorStats.AddRow(ui, "Light.Shadow.Row".AsLocale("Shadow here"), LocaleText.Plain(LocaleManager.ResolveEnglish(in first)));
        if (text?.Slot != null)
        {
            var readout = text.Slot.AttachComponent<LightShadowReadout>();
            readout.Persistent = false;
            readout.Light.Target = this;
            readout.Label.Target = text;
            readout.Shown.DriveTarget(text.Content);
        }
        var bakeText = InspectorStats.AddRow(ui, LightBakingLocale.Title, LightBakingLocale.NoSetup);
        var baking = bakeText.Slot.AttachComponent<LightBakingReadout>();
        baking.Persistent = false;
        baking.Light.Target = this;
        baking.Label.Target = bakeText;
        baking.Shown.DriveTarget(bakeText.Content);
        InspectorUI.FixedRow(ui.Root, "Baking actions", InspectorUI.RowHeight, out var buttons, ui.Root);
        InspectorUI.RelayButton(buttons, this, "bake", LightBakingLocale.Bake, 0f).ActOnRelease.Value = true;
        InspectorUI.RelayButton(buttons, this, "bake-settings", LightBakingLocale.Settings, 0f).ActOnRelease.Value = true;
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument is not ("bake" or "bake-settings")) return;
        var wizard = LightBakingWizard.Spawn(World, this);
        if (argument == "bake" && wizard?.Lighting.Target != null && wizard.LightMode.Value != BakedLightMode.Realtime)
            wizard.StartBake();
    }

    public LocaleText DescribeShadow()
    {
        var (state, budget) = LocalShadow?.Invoke() ?? (LightShadowState.Unknown, 0);
        return Describe(state, budget);
    }

    private static LocaleText Describe(LightShadowState state, int budget) => state switch
    {
        LightShadowState.Off => "Light.Shadow.Off".AsLocale("none, shadows are off"),
        LightShadowState.Drawn => "Light.Shadow.Drawn".AsLocale("drawn"),
        LightShadowState.Dropped => "Light.Shadow.Dropped".AsLocale(
            "dropped: only the {0} point and spot lights that matter most to this view draw a shadow (Shadowed Lights under Settings, Graphics, Desktop or VR)",
            budget),
        LightShadowState.Sun => "Light.Shadow.Sun".AsLocale("drawn, a directional light's shadow is never budgeted"),
        LightShadowState.Standalone => "Light.Shadow.Standalone".AsLocale("none, a standalone headset draws only the sun's shadow"),
        LightShadowState.Hidden => "Light.Shadow.Hidden".AsLocale("none, the light is off"),
        _ => "Light.Shadow.Unknown".AsLocale("not drawn here"),
    };

    // LightColor as authored, NOT times Intensity. intensity is brightness on the same hue,
    // folding it in makes eyedropping a dim lamp give black -xlinka
    public bool TryGetPrimaryColor(out colorHDR color)
    {
        color = LightColor.Value;
        return true;
    }
}
