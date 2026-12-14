// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components;

public readonly struct SunShadowLayout
{
    // world metres from the eye, viewer scale already in
    public readonly float MaxDistance;

    // 1, 2 or 4
    public readonly int Cascades;

    // where each cascade ends as a share of MaxDistance, the ones past Cascades stay 1
    public readonly float Split1;
    public readonly float Split2;
    public readonly float Split3;

    // share of MaxDistance the shadow starts fading out from
    public readonly float FadeStart;

    public readonly bool BlendSplits;

    public SunShadowLayout(float maxDistance, int cascades, float split1, float split2, float split3, float fadeStart, bool blendSplits)
    {
        MaxDistance = maxDistance;
        Cascades = cascades;
        Split1 = split1;
        Split2 = split2;
        Split3 = split3;
        FadeStart = fadeStart;
        BlendSplits = blendSplits;
    }
}

// headset-wide cascades waste resolution at default splits
// scale range with viewer size and use geometric splits with broad fades to limit visible seams - xlinka
public static class SunShadowPlanner
{
    // viewer size past these is clamped. a 4x giant already pays about five times the caster draws in a normal world
    public const float MinViewScale = 0.05f;
    public const float MaxViewScale = 4f;

    // metres at viewer size one, the log spacing starts here
    public const float NearDetail = 1f;

    // four cascades take this much of each split from the log spacing and the rest from even steps, pure log leaves
    // 16 to 40 m all in the last cascade. two cascades split at the log middle, a seam where both sides are equally
    // coarse for what they cover
    public const float LogShare = 0.75f;

    // 0.8 is the renderers default and a fifth of the range reads as a cut, this halves how much a shadow changes when
    // you turn your head 30 deg
    public const float FadeStart = 0.6f;

    // standalone keeps one cascade over this many metres at viewer size one
    public const float StandaloneDistance = 20f;

    public static float ViewScale(float scale)
        => float.IsFinite(scale) && scale > 0f ? System.Math.Clamp(scale, MinViewScale, MaxViewScale) : 1f;

    public static int CascadesOf(ShadowSplitMode mode) => mode switch
    {
        ShadowSplitMode.Orthogonal => 1,
        ShadowSplitMode.Two => 2,
        _ => 4,
    };

    // use four headset cascades to reduce near-field seams without changing map size
    // hard filtering skips blending because it doubles samples - xlinka
    public static SunShadowLayout Plan(float authoredDistance, ShadowSplitMode splits, float distanceScale, float viewScale,
        bool headset, bool standalone, bool hard)
    {
        float scale = ViewScale(viewScale);
        float authored = float.IsFinite(authoredDistance) ? authoredDistance : 0f;
        float setting = float.IsFinite(distanceScale) && distanceScale > 0f ? distanceScale : 1f;
        float distance = MathF.Max(1f, authored * setting) * scale;

        int cascades = CascadesOf(splits);
        if (headset && cascades == 2)
            cascades = 4;
        if (standalone)
        {
            cascades = 1;
            distance = MathF.Min(distance, StandaloneDistance * scale);
        }

        float near = NearDetail * scale;
        float split1 = 1f, split2 = 1f, split3 = 1f;
        if (cascades == 2)
        {
            split1 = Share(1, 2, near, distance, 1f);
        }
        else if (cascades == 4)
        {
            split1 = Share(1, 4, near, distance, LogShare);
            split2 = MathF.Max(split1 + 0.01f, Share(2, 4, near, distance, LogShare));
            split3 = MathF.Max(split2 + 0.01f, Share(3, 4, near, distance, LogShare));
        }

        return new SunShadowLayout(distance, cascades, split1, split2, split3, FadeStart, cascades > 1 && !hard);
    }

    // where split index of count ends as a share of the distance
    public static float Share(int index, int count, float near, float distance, float logShare)
    {
        if (!(distance > 0f))
            return 1f;
        float t = index / (float)count;
        float even = distance * t;
        float log = near < distance ? near * MathF.Pow(distance / near, t) : even;
        float at = logShare * log + (1f - logShare) * even;
        return System.Math.Clamp(at / distance, 0.01f, 0.99f);
    }
}
