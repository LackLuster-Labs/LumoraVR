// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// the eye adjusting to how bright the place is, darker spots brighten and bright ones darken. light is in stops on the
// photographic scale at ISO 100, the average light is 0.125 * 2^EV. it settles where the average light sits at 0.4,
// moved by Compensation. desktop and headset eyes and cameras with post on, never standalone headsets. a zone fades it
// in and out - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class AutoExposure : PostLookEffect
{
    // darkest light it still brightens for, -1 when unset
    [Range(-8f, 16f, "0.0")]
    public readonly Sync<float?> MinEV;

    // brightest light it still darkens for, 4 when unset
    [Range(-8f, 16f, "0.0")]
    public readonly Sync<float?> MaxEV;

    // how quickly it settles, roughly the share of the way it goes each second. 1 when unset
    [Range(0.05f, 10f, "0.00")]
    public readonly Sync<float?> Speed;

    // stops on top of where it settles
    [Range(-8f, 8f, "0.00")]
    public readonly Sync<float?> Compensation;

    public AutoExposure()
    {
        MinEV = new Sync<float?>(this, null);
        MaxEV = new Sync<float?>(this, null);
        Speed = new Sync<float?>(this, null);
        Compensation = new Sync<float?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        layer.AutoExposure = 1f;
        if (MinEV.Value is { } min)
            layer.ExposureMinEV = min;
        if (MaxEV.Value is { } max)
            layer.ExposureMaxEV = max;
        if (Speed.Value is { } speed)
            layer.ExposureSpeed = speed;
        if (Compensation.Value is { } compensation)
            layer.ExposureCompensation = compensation;
    }
}
