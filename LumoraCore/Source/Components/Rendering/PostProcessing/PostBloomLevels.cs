// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components;

// how much of each blur size goes into the glow, smallest first. each size is twice as wide as the one before it
[InlineArray(Count)]
public struct PostBloomLevels
{
    public const int Count = 7;

    private float _level;

    // what every world drew with before a world could set its own
    public static PostBloomLevels Plain
    {
        get
        {
            var levels = new PostBloomLevels();
            levels[1] = 0.8f;
            levels[2] = 0.4f;
            levels[3] = 0.1f;
            return levels;
        }
    }

    private const float PlainTotal = 1.3f;

    // 0 keeps the glow tight round whatever shines, 1 spreads it into a wide haze. the sizes always add up to the plain
    // total, spreading moves the glow outward without adding any - xlinka
    public static PostBloomLevels FromSpread(float spread)
    {
        spread = float.IsFinite(spread) ? System.Math.Clamp(spread, 0f, 1f) : 0f;
        float centre = 0.5f + spread * 5f;
        var levels = new PostBloomLevels();
        float total = 0f;
        for (int i = 0; i < Count; i++)
        {
            float away = (i - centre) / 0.85f;
            levels[i] = MathF.Exp(-0.5f * away * away);
            total += levels[i];
        }
        float scale = PlainTotal / total;
        for (int i = 0; i < Count; i++)
            levels[i] *= scale;
        return levels;
    }

    // exact at 1 like the rest of the look
    public static PostBloomLevels Lerp(in PostBloomLevels a, in PostBloomLevels b, float t)
    {
        if (t >= 1f)
            return b;
        var levels = new PostBloomLevels();
        for (int i = 0; i < Count; i++)
            levels[i] = a[i] + (b[i] - a[i]) * t;
        return levels;
    }

    public readonly bool SameAs(in PostBloomLevels other)
    {
        for (int i = 0; i < Count; i++)
        {
            if (this[i] != other[i])
                return false;
        }
        return true;
    }
}
