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
    }

    // exact at 1, a + (b - a) * 1 can miss b in the last bit and a saved world has to come out as it always did
    private static float Lerp(float a, float b, float t) => t >= 1f ? b : a + (b - a) * t;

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
