// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the look at a point: plain, then the world's PostProcessing whole, then each zone lowest Priority first pulled in by
// how far the point is inside it. a value nothing sets stays plain - xlinka
public static class PostLookResolver
{
    public struct Zone
    {
        public PostLookLayer Layer;
        public float Influence;
        public int Priority;
        // the zone's RefID, ties go to the lower one like PostProcessing's
        public ulong Order;
    }

    private static readonly Comparison<Zone> ByPriority = static (a, b)
        => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.Order.CompareTo(b.Order);

    public static void SortZones(List<Zone> zones) => zones.Sort(ByPriority);

    // zones in SortZones order
    public static void Resolve(PostLook into, PostLookLayer? global, List<Zone> zones)
    {
        into.Reset();
        if (global != null)
            Blend(into, global, 1f);
        for (int i = 0; i < zones.Count; i++)
        {
            var zone = zones[i];
            if (zone.Layer != null)
                Blend(into, zone.Layer, zone.Influence);
        }
        into.Sanitize();
    }

    // the effect components beside an anchor, in slot order so a later one wins a field both set
    public static void CollectEffects(Slot? slot, PostLookLayer layer)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            var component = components[i];
            if (component is IPostLookEffect effect && !component.IsDestroyed && component.Enabled)
                effect.Contribute(layer);
        }
    }

    // the curve has no in-between, it switches at half
    public static void Blend(PostLook look, PostLookLayer layer, float weight)
    {
        if (!(weight > 0f))
            return;
        if (weight > 1f)
            weight = 1f;
        if (layer.Tonemap is { } curve && weight >= 0.5f)
            look.Tonemap = curve;
        if (layer.Exposure is { } exposure)
            look.Exposure = Lerp(look.Exposure, exposure, weight);
        if (layer.WhitePoint is { } white)
            look.WhitePoint = Lerp(look.WhitePoint, white, weight);
        if (layer.Brightness is { } brightness)
            look.Brightness = Lerp(look.Brightness, brightness, weight);
        if (layer.Contrast is { } contrast)
            look.Contrast = Lerp(look.Contrast, contrast, weight);
        if (layer.Saturation is { } saturation)
            look.Saturation = Lerp(look.Saturation, saturation, weight);

        if (layer.ExposureEV is { } ev)
            look.ExposureEV = Lerp(look.ExposureEV, ev, weight);
        if (layer.AdjustContrast is { } adjustContrast)
            look.AdjustContrast = Lerp(look.AdjustContrast, adjustContrast, weight);
        if (layer.AdjustSaturation is { } adjustSaturation)
            look.AdjustSaturation = Lerp(look.AdjustSaturation, adjustSaturation, weight);
        if (layer.HueShift is { } hue)
            look.HueShift = Lerp(look.HueShift, hue, weight);
        if (layer.ColorFilter is { } filter)
            look.ColorFilter = Lerp(look.ColorFilter, filter, weight);
        if (layer.Temperature is { } temperature)
            look.Temperature = Lerp(look.Temperature, temperature, weight);
        if (layer.Tint is { } tint)
            look.Tint = Lerp(look.Tint, tint, weight);
        if (layer.Lift is { } lift)
            look.Lift = Lerp(look.Lift, lift, weight);
        if (layer.LiftOffset is { } liftOffset)
            look.LiftOffset = Lerp(look.LiftOffset, liftOffset, weight);
        if (layer.Gamma is { } gamma)
            look.Gamma = Lerp(look.Gamma, gamma, weight);
        if (layer.GammaOffset is { } gammaOffset)
            look.GammaOffset = Lerp(look.GammaOffset, gammaOffset, weight);
        if (layer.Gain is { } gain)
            look.Gain = Lerp(look.Gain, gain, weight);
        if (layer.GainOffset is { } gainOffset)
            look.GainOffset = Lerp(look.GainOffset, gainOffset, weight);
        if (layer.MixRed is { } mixRed)
            look.MixRed = Lerp(look.MixRed, mixRed, weight);
        if (layer.MixGreen is { } mixGreen)
            look.MixGreen = Lerp(look.MixGreen, mixGreen, weight);
        if (layer.MixBlue is { } mixBlue)
            look.MixBlue = Lerp(look.MixBlue, mixBlue, weight);
        if (layer.Table is { } table)
            TakeOverTables(look, table, weight);

        if (layer.BloomIntensity is { } bloom)
            look.BloomIntensity = Lerp(look.BloomIntensity, bloom, weight);
        if (layer.BloomThreshold is { } threshold)
            look.BloomThreshold = Lerp(look.BloomThreshold, threshold, weight);
        if (layer.BloomSoftness is { } softness)
            look.BloomSoftness = Lerp(look.BloomSoftness, softness, weight);
        if (layer.BloomSpread is { } spread)
            look.BloomLevels = PostBloomLevels.Lerp(look.BloomLevels, PostBloomLevels.FromSpread(spread), weight);
        if (layer.BloomClamp is { } clamp)
            look.BloomClamp = Lerp(look.BloomClamp, clamp, weight);
        if (layer.BloomTint is { } bloomTint)
            look.BloomTint = Lerp(look.BloomTint, bloomTint, weight);
        // nothing to cross from, it comes in with its intensity. over another picture it switches at half
        if (layer.BloomDirt is { } dirt && (look.BloomDirt == null || weight >= 0.5f))
            look.BloomDirt = dirt;
        if (layer.BloomDirtIntensity is { } dirtIntensity)
            look.BloomDirtIntensity = Lerp(look.BloomDirtIntensity, dirtIntensity, weight);
        if (layer.BloomBlend is { } blend && weight >= 0.5f)
            look.BloomBlend = blend;

        if (layer.AutoExposure is { } adapt)
            look.AutoExposure = Lerp(look.AutoExposure, adapt, weight);
        if (layer.ExposureMinEV is { } minEV)
            look.ExposureMinEV = Lerp(look.ExposureMinEV, minEV, weight);
        if (layer.ExposureMaxEV is { } maxEV)
            look.ExposureMaxEV = Lerp(look.ExposureMaxEV, maxEV, weight);
        if (layer.ExposureSpeed is { } speed)
            look.ExposureSpeed = Lerp(look.ExposureSpeed, speed, weight);
        if (layer.ExposureCompensation is { } compensation)
            look.ExposureCompensation = Lerp(look.ExposureCompensation, compensation, weight);

        if (layer.OcclusionIntensity is { } occlusion)
            look.OcclusionIntensity = Lerp(look.OcclusionIntensity, occlusion, weight);
        if (layer.OcclusionRadius is { } radius)
            look.OcclusionRadius = Lerp(look.OcclusionRadius, radius, weight);

        if (layer.VignetteIntensity is { } vignette)
            look.VignetteIntensity = Lerp(look.VignetteIntensity, vignette, weight);
        if (layer.VignetteSmoothness is { } vignetteSmoothness)
            look.VignetteSmoothness = Lerp(look.VignetteSmoothness, vignetteSmoothness, weight);
        if (layer.VignetteRoundness is { } roundness)
            look.VignetteRoundness = Lerp(look.VignetteRoundness, roundness, weight);
        if (layer.VignetteRounded is { } rounded && weight >= 0.5f)
            look.VignetteRounded = rounded;
        if (layer.VignetteCenter is { } center)
            look.VignetteCenter = weight >= 1f ? center : look.VignetteCenter + (center - look.VignetteCenter) * weight;
        if (layer.VignetteColor is { } vignetteColor)
            look.VignetteColor = Lerp(look.VignetteColor, vignetteColor, weight);
        // like the lens dirt, over no mask it comes in with its fade, over another one it switches at half
        if (layer.VignetteMask is { } mask && (look.VignetteMask == null || weight >= 0.5f))
            look.VignetteMask = mask;
        if (layer.VignetteMasked is { } masked)
            look.VignetteMasked = Lerp(look.VignetteMasked, masked, weight);
        if (layer.VignetteOpacity is { } opacity)
            look.VignetteOpacity = Lerp(look.VignetteOpacity, opacity, weight);

        if (layer.GrainIntensity is { } grain)
            look.GrainIntensity = Lerp(look.GrainIntensity, grain, weight);
        if (layer.GrainSize is { } grainSize)
            look.GrainSize = Lerp(look.GrainSize, grainSize, weight);
        if (layer.GrainColored is { } colored && weight >= 0.5f)
            look.GrainColored = colored;

        if (layer.Aberration is { } aberration)
            look.Aberration = Lerp(look.Aberration, aberration, weight);

        if (layer.DepthOfField is { } depth)
            look.DepthOfField = Lerp(look.DepthOfField, depth, weight);
        if (layer.FocusDistance is { } focus)
            look.FocusDistance = Lerp(look.FocusDistance, focus, weight);
        if (layer.FocusRange is { } focusRange)
            look.FocusRange = Lerp(look.FocusRange, focusRange, weight);
        if (layer.FocusFalloff is { } falloff)
            look.FocusFalloff = Lerp(look.FocusFalloff, falloff, weight);
        if (layer.BlurAmount is { } blur)
            look.BlurAmount = Lerp(look.BlurAmount, blur, weight);
        if (layer.NearBlur is { } near && weight >= 0.5f)
            look.NearBlur = near;
        if (layer.FarBlur is { } far && weight >= 0.5f)
            look.FarBlur = far;
    }

    // a layer's table takes over from the ones under it by its weight, so a zone with its own table replaces the
    // world's inside it and the two cross over through the blend
    private static void TakeOverTables(PostLook look, in PostLookTable table, float weight)
    {
        int kept = 0;
        for (int i = 0; i < look.TableCount; i++)
        {
            float contribution = look.Tables[i].Contribution * (1f - weight);
            if (contribution > 0f)
                look.Tables[kept++] = look.Tables[i].WithContribution(contribution);
        }
        for (int i = kept; i < look.TableCount; i++)
            look.Tables[i] = default;
        look.TableCount = kept;
        float own = table.Contribution * weight;
        if (!(own > 0f) || table.Texels == null)
            return;
        // full, the faintest one under it goes
        if (look.TableCount == PostLook.MaxTables)
        {
            int faintest = 0;
            for (int i = 1; i < look.TableCount; i++)
            {
                if (look.Tables[i].Contribution < look.Tables[faintest].Contribution)
                    faintest = i;
            }
            for (int i = faintest; i < look.TableCount - 1; i++)
                look.Tables[i] = look.Tables[i + 1];
            look.TableCount--;
        }
        look.Tables[look.TableCount++] = table.WithContribution(own);
    }

    // exact at 1, a + (b - a) * 1 can miss b in the last bit and a saved world has to come out as it always did
    private static float Lerp(float a, float b, float t) => t >= 1f ? b : a + (b - a) * t;

    private static float3 Lerp(float3 a, float3 b, float t) => t >= 1f ? b : a + (b - a) * t;

    // an effect beside an anchor changed, the anchor takes its layer again
    public static void TouchAnchors(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is (PostProcessing or PostProcessingZone or ItemPostProcessing) and { IsDestroyed: false } anchor)
                anchor.MarkChangeDirty();
        }
    }

    // 1 inside, down to 0 at BlendDistance outside, times Weight. place, turn and scale are the zone slot's in world
    // space
    public static float Influence(PostProcessingZoneShape shape, float3 size, float radius, float blendDistance, float weight,
        float3 position, floatQ rotation, float3 scale, float3 point)
    {
        if (!(weight > 0f))
            return 0f;
        if (weight > 1f)
            weight = 1f;
        float outside = DistanceOutside(shape, size, radius, position, rotation, scale, point);
        if (outside <= 0f)
            return weight;
        if (!(blendDistance > 0f) || !(outside < blendDistance))
            return 0f;
        return weight * (1f - outside / blendDistance);
    }

    // metres from the point to the shape, 0 inside. anything not finite reaches nowhere
    public static float DistanceOutside(PostProcessingZoneShape shape, float3 size, float radius, float3 position, floatQ rotation,
        float3 scale, float3 point)
    {
        if (shape == PostProcessingZoneShape.Global)
            return 0f;
        float3 offset = point - position;
        float distance;
        if (shape == PostProcessingZoneShape.Sphere)
        {
            float reach = MathF.Abs(radius) * MathF.Max(MathF.Abs(scale.x), MathF.Max(MathF.Abs(scale.y), MathF.Abs(scale.z)));
            distance = MathF.Max(0f, offset.Length - reach);
        }
        else
        {
            // the slot's own axes in world metres, a box scaled along its axes stays a box
            float3 local = rotation.Inverse * offset;
            float3 half = new float3(MathF.Abs(size.x * scale.x), MathF.Abs(size.y * scale.y), MathF.Abs(size.z * scale.z)) * 0.5f;
            var past = new float3(
                MathF.Max(0f, MathF.Abs(local.x) - half.x),
                MathF.Max(0f, MathF.Abs(local.y) - half.y),
                MathF.Max(0f, MathF.Abs(local.z) - half.z));
            distance = past.Length;
        }
        return float.IsFinite(distance) ? distance : float.PositiveInfinity;
    }
}
