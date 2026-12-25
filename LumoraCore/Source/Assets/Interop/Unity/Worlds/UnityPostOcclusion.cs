// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// a profile's ambient occlusion settled over its volumes. its intensity lands as the multiplier on the viewer's own
// strength, 1 leaves it as they set it. only the scalable mode has a radius. quality and filter knobs have nothing to
// land on and are dropped quietly
internal sealed class UnityPostOcclusion
{
    private const int ScalableMode = 0;

    public float Intensity;
    public float? Radius;
    public readonly List<string> Unread = new();

    // null when the layers leave occlusion off
    public static UnityPostOcclusion? Settle(IEnumerable<(UnityPostEffect Effect, float Weight, bool VolumeProfile)> layers)
    {
        bool enabled = false;
        int mode = 1;
        float intensity = 0f, radius = 0.25f, thickness = 1f, direct = 0f, ambientOnly = 1f;
        float colour = 0f;
        foreach (var (effect, weight, _) in layers)
        {
            if (!effect.Active || effect.Name != "AmbientOcclusion" || !(weight > 0f))
                continue;
            float w = MathF.Min(weight, 1f);
            foreach (var p in effect.Overridden)
            {
                float Num(float current) => current + (p.Number - current) * w;
                switch (p.Name)
                {
                    case "enabled": enabled = p.Number != 0f; break;
                    case "mode": mode = (int)p.Number; break;
                    case "intensity": intensity = Num(intensity); break;
                    case "radius": radius = Num(radius); break;
                    case "thicknessModifier": thickness = Num(thickness); break;
                    case "directLightingStrength": direct = Num(direct); break;
                    case "ambientOnly": ambientOnly = p.Number; break;
                    case "color": colour = MathF.Max(p.Vector.x, MathF.Max(p.Vector.y, p.Vector.z)); break;
                }
            }
        }
        if (!enabled)
            return null;
        var occlusion = new UnityPostOcclusion
        {
            Intensity = MathF.Max(0f, intensity),
            Radius = mode == ScalableMode ? MathF.Max(0.05f, radius) : null,
        };
        if (thickness != 1f)
            occlusion.Unread.Add("AmbientOcclusion.thicknessModifier");
        if (direct != 0f)
            occlusion.Unread.Add("AmbientOcclusion.directLightingStrength");
        if (ambientOnly == 0f)
            occlusion.Unread.Add("AmbientOcclusion.ambientOnly");
        if (colour != 0f)
            occlusion.Unread.Add("AmbientOcclusion.color");
        return occlusion;
    }

    public bool SameAs(UnityPostOcclusion? other) => other != null && Intensity == other.Intensity && Radius == other.Radius;
}
