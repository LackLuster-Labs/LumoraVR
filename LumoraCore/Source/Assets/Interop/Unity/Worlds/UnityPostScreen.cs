// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a profile's vignette, grain, colour fringes and depth of field settled over its volumes and put in our terms. each
// group is on only when its effect is. a lens depth of field becomes a sharp band round the focus from the thin lens
// with a 0.03 mm circle, a gaussian one a far blur from its start to its end. the vignette shape here is our own, the
// numbers cross 1:1 and land close, not identical -xlinka
internal sealed class UnityPostScreen
{
    private const float CircleOfConfusion = 0.00003f;

    public bool Vignette;
    public float VignetteIntensity, VignetteSmoothness, VignetteRoundness, VignetteOpacity;
    public bool VignetteRounded;
    public float2 VignetteCenter;
    public float3 VignetteColor;
    public string? VignetteMask;

    public bool Grain;
    public float GrainIntensity, GrainSize;
    public bool GrainColored;

    public bool Fringe;
    public float FringeIntensity;

    public bool Depth;
    public float FocusDistance, FocusRange, Falloff, Amount;
    public bool NearBlur, FarBlur;

    public readonly List<string> Unread = new();

    // the params one effect ends up with over the layers, numbers and vectors pulled toward each layer by its weight,
    // choices and pictures taken once the weight is past 0
    private sealed class Settled
    {
        public bool On, VolumeProfile;
        public readonly Dictionary<string, UnityPostParam> Values = new(StringComparer.Ordinal);

        public float Number(string key, float fallback) => Values.TryGetValue(key, out var p) && p.Kind == UnityPostValueKind.Number ? p.Number : fallback;

        public float4 Vector(string key, float4 fallback)
            => Values.TryGetValue(key, out var p) && p.Kind is UnityPostValueKind.Vector or UnityPostValueKind.Color ? p.Vector : fallback;

        public string? Picture(string key) => Values.TryGetValue(key, out var p) ? p.Texture : null;

        public bool Has(string key) => Values.ContainsKey(key);
    }

    private static Settled? Gather(IEnumerable<(UnityPostEffect Effect, float Weight, bool VolumeProfile)> layers, params string[] names)
    {
        Settled? s = null;
        foreach (var (effect, weight, newer) in layers)
        {
            if (!effect.Active || Array.IndexOf(names, effect.Name) < 0 || !(weight > 0f))
                continue;
            s ??= new Settled { VolumeProfile = newer };
            // a newer format effect is on by being there
            if (newer)
                s.On = true;
            float w = MathF.Min(weight, 1f);
            foreach (var p in effect.Overridden)
            {
                if (p.Name == "enabled")
                {
                    s.On = p.Number != 0f;
                    continue;
                }
                if (!s.Values.TryGetValue(p.Name, out var had) || w >= 1f || p.Kind is UnityPostValueKind.Texture or UnityPostValueKind.Curve)
                {
                    s.Values[p.Name] = p;
                    continue;
                }
                s.Values[p.Name] = new UnityPostParam
                {
                    Name = p.Name,
                    Kind = p.Kind,
                    Number = had.Number + (p.Number - had.Number) * w,
                    Vector = new float4(had.Vector.x + (p.Vector.x - had.Vector.x) * w, had.Vector.y + (p.Vector.y - had.Vector.y) * w,
                        had.Vector.z + (p.Vector.z - had.Vector.z) * w, had.Vector.w + (p.Vector.w - had.Vector.w) * w),
                };
            }
        }
        return s is { On: true } ? s : null;
    }

    public static UnityPostScreen Settle(IEnumerable<(UnityPostEffect Effect, float Weight, bool VolumeProfile)> layers)
    {
        var list = new List<(UnityPostEffect, float, bool)>(layers);
        var screen = new UnityPostScreen();

        if (Gather(list, "Vignette") is { } v)
        {
            screen.Vignette = true;
            var colour = v.Vector("color", new float4(0f, 0f, 0f, 1f));
            var center = v.Vector("center", new float4(0.5f, 0.5f, 0f, 0f));
            screen.VignetteColor = new float3(UnityPostGrade.SrgbToLinear(colour.x), UnityPostGrade.SrgbToLinear(colour.y), UnityPostGrade.SrgbToLinear(colour.z));
            // the package counts the view up from the bottom, the view here counts down from the top
            screen.VignetteCenter = new float2(center.x, 1f - center.y);
            screen.VignetteIntensity = System.Math.Clamp(v.Number("intensity", 0f), 0f, 1f);
            screen.VignetteSmoothness = System.Math.Clamp(v.Number("smoothness", 0.2f), 0f, 1f);
            screen.VignetteRoundness = System.Math.Clamp(v.Number("roundness", 1f), 0f, 1f);
            screen.VignetteRounded = v.Number("rounded", 0f) != 0f;
            screen.VignetteOpacity = System.Math.Clamp(v.Number("opacity", 1f), 0f, 1f);
            if (!v.VolumeProfile && (int)v.Number("mode", 0f) == 1)
                screen.VignetteMask = v.Picture("mask");
        }

        if (Gather(list, "Grain", "FilmGrain") is { } g)
        {
            screen.Grain = true;
            screen.GrainIntensity = System.Math.Clamp(g.Number("intensity", 0f), 0f, 1f);
            screen.GrainSize = System.Math.Clamp(g.Number("size", 1f), 1f, 8f);
            screen.GrainColored = g.VolumeProfile ? false : g.Number("colored", 1f) != 0f;
            if (g.Has("lumContrib") || g.Has("response"))
                screen.Unread.Add("Grain.response");
            if (g.Has("type") || g.Has("texture"))
                screen.Unread.Add("Grain.type");
        }

        if (Gather(list, "ChromaticAberration") is { } c)
        {
            screen.Fringe = true;
            screen.FringeIntensity = System.Math.Clamp(c.Number("intensity", 0f), 0f, 1f);
            if (c.Picture("spectralLut") != null)
                screen.Unread.Add("ChromaticAberration.spectralLut");
        }

        if (Gather(list, "DepthOfField") is { } d)
        {
            int mode = d.VolumeProfile ? (int)d.Number("mode", 0f) : 2;
            if (mode == 1)
            {
                float start = MathF.Max(0f, d.Number("gaussianStart", 10f));
                float end = MathF.Max(start, d.Number("gaussianEnd", 30f));
                screen.Depth = true;
                screen.FocusDistance = start;
                screen.FocusRange = 0f;
                screen.Falloff = end - start;
                screen.Amount = System.Math.Clamp(d.Number("gaussianMaxRadius", 1f) * 0.1f, 0f, 1f);
                screen.NearBlur = false;
                screen.FarBlur = true;
            }
            else if (mode == 2)
            {
                float focus = MathF.Max(0.1f, d.Number("focusDistance", 10f));
                float aperture = MathF.Max(0.05f, d.Number("aperture", 5.6f));
                float focal = MathF.Max(1f, d.Number("focalLength", 50f)) * 0.001f;
                screen.Depth = true;
                screen.FocusDistance = focus;
                screen.FocusRange = 2f * aperture * CircleOfConfusion * focus * focus / (focal * focal);
                screen.Falloff = focus;
                screen.Amount = d.VolumeProfile ? 0.1f : (int)d.Number("kernelSize", 1f) switch
                {
                    0 => 0.05f,
                    2 => 0.15f,
                    3 => 0.2f,
                    _ => 0.1f,
                };
                screen.NearBlur = true;
                screen.FarBlur = true;
            }
        }
        return screen;
    }
}
