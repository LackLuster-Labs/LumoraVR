// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class AtmosphereSkyMaterial : MaterialProvider, ISkyboxMaterial
{
    [Group("Atmosphere")]
    [Range(0f, 5f, "0.00")]
    public readonly Sync<float> AtmosphereThickness;
    public readonly Sync<color> SkyTint;
    public readonly Sync<color> GroundColor;
    [Range(0f, 8f, "0.00")]
    public readonly Sync<float> Exposure;

    [Group("Sun")]
    public readonly SyncRef<Light> Sun;
    public readonly Sync<AtmosphereSunDisc> SunQuality;
    [Range(0f, 1f, "0.000")]
    public readonly Sync<float> SunSize;

    // sun direction with no light set, same as the package sky fallback
    private static readonly float3 UnlitSunDirection = new float3(-0.57735f, 0.57735f, 0.57735f);

    private ChangeFollow? _follow;
    private Slot? _sunSlot;
    private Action<Slot>? _sunMoved;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public AtmosphereSkyMaterial()
    {
        AtmosphereThickness = new Sync<float>(this, 1f);
        SkyTint = new Sync<color>(this, new color(0.5f, 0.5f, 0.5f, 1f));
        GroundColor = new Sync<color>(this, new color(0.25f, 0.25f, 0.25f, 1f));
        Exposure = new Sync<float>(this, 1.3f);
        Sun = new SyncRef<Light>(this);
        SunQuality = new Sync<AtmosphereSunDisc>(this, AtmosphereSunDisc.HighQuality);
        SunSize = new Sync<float>(this, 0.04f);
    }

    public void ResolveSun(out float3 towardSun, out color sunColor, out float intensity)
    {
        var light = Sun.Target;
        if (light == null || light.IsDestroyed || light.Slot == null)
        {
            towardSun = UnlitSunDirection;
            sunColor = color.White;
            intensity = 1f;
            return;
        }
        // a light shines down its slots -Z with the offset applied so the sun sits along +Z the same way
        towardSun = light.Slot.GlobalRotation * light.RotationOffset.Value * float3.Forward;
        sunColor = light.LightColor.Value;
        intensity = light.Intensity.Value;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // colour and strength are the light's own fields, its facing is the slot transform which no field change
        // reports
        // so that follows the slot's move notice, nothing runs per frame
        var light = Sun.Target;
        var follow = _follow ??= new ChangeFollow(this);
        follow.Begin();
        follow.AddRef(Sun);
        if (light != null)
        {
            follow.Add(light.LightColor);
            follow.Add(light.Intensity);
        }
        follow.End();
        FollowSunSlot(light?.Slot);
    }

    public override void OnDestroy()
    {
        _follow?.Clear();
        FollowSunSlot(null);
        base.OnDestroy();
    }

    private void FollowSunSlot(Slot? slot)
    {
        if (ReferenceEquals(slot, _sunSlot))
            return;
        if (_sunSlot != null && _sunMoved != null)
            _sunSlot.WorldTransformChanged -= _sunMoved;
        _sunSlot = slot;
        if (slot != null)
            slot.WorldTransformChanged += _sunMoved ??= _ => MarkChangeDirty();
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetCustomShader("res://Shaders/Mat_AtmosphereSky.gdshader");
        ResolveSun(out var towardSun, out var sunColor, out var intensity);

        asset.SetFloat("AtmosphereThickness", AtmosphereThickness.Value);
        asset.SetColor("SkyTint", (colorHDR)SkyTint.Value);
        asset.SetColor("GroundColor", (colorHDR)GroundColor.Value);
        asset.SetFloat("Exposure", Exposure.Value);
        asset.SetFloat3("SunDirection", towardSun);
        asset.SetColor("SunColor", (colorHDR)sunColor);
        asset.SetFloat("SunIntensity", intensity);
        asset.SetFloat("SunSize", SunSize.Value);
        asset.SetInt("SunDisc", (int)SunQuality.Value);
    }
}
