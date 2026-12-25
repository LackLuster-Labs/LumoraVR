// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// the range and default each known parameter has where it is authored, both profile formats. unknown ones carry none
internal static class UnityPostRanges
{
    private static readonly Dictionary<string, (float? Min, float? Max, float? Default)> Known = new(StringComparer.Ordinal)
    {
        ["Bloom.intensity"] = (0f, null, 0f),
        ["Bloom.threshold"] = (0f, null, 1f),
        ["Bloom.softKnee"] = (0f, 1f, 0.5f),
        ["Bloom.clamp"] = (null, null, 65472f),
        ["Bloom.diffusion"] = (1f, 10f, 7f),
        ["Bloom.anamorphicRatio"] = (-1f, 1f, 0f),
        ["Bloom.dirtIntensity"] = (0f, null, 0f),
        ["AmbientOcclusion.intensity"] = (0f, 4f, 0f),
        ["AmbientOcclusion.thicknessModifier"] = (1f, 10f, 1f),
        ["AmbientOcclusion.directLightingStrength"] = (0f, 1f, 0f),
        ["AmbientOcclusion.radius"] = (0.0001f, null, 0.25f),
        ["Vignette.intensity"] = (0f, 1f, 0f),
        ["Vignette.smoothness"] = (0.01f, 1f, 0.2f),
        ["Vignette.roundness"] = (0f, 1f, 1f),
        ["Vignette.opacity"] = (0f, 1f, 1f),
        ["ColorGrading.toneCurveToeStrength"] = (0f, 1f, 0f),
        ["ColorGrading.toneCurveToeLength"] = (0f, 1f, 0.5f),
        ["ColorGrading.toneCurveShoulderStrength"] = (0f, 1f, 0f),
        ["ColorGrading.toneCurveShoulderLength"] = (0f, null, 0.5f),
        ["ColorGrading.toneCurveShoulderAngle"] = (0f, 1f, 0f),
        ["ColorGrading.toneCurveGamma"] = (0.001f, null, 1f),
        ["ColorGrading.ldrLutContribution"] = (0f, 1f, 1f),
        ["ColorGrading.temperature"] = (-100f, 100f, 0f),
        ["ColorGrading.tint"] = (-100f, 100f, 0f),
        ["ColorGrading.hueShift"] = (-180f, 180f, 0f),
        ["ColorGrading.saturation"] = (-100f, 100f, 0f),
        ["ColorGrading.brightness"] = (-100f, 100f, 0f),
        ["ColorGrading.postExposure"] = (null, null, 0f),
        ["ColorGrading.contrast"] = (-100f, 100f, 0f),
        ["ColorGrading.mixerRedOutRedIn"] = (-200f, 200f, 100f),
        ["ColorGrading.mixerRedOutGreenIn"] = (-200f, 200f, 0f),
        ["ColorGrading.mixerRedOutBlueIn"] = (-200f, 200f, 0f),
        ["ColorGrading.mixerGreenOutRedIn"] = (-200f, 200f, 0f),
        ["ColorGrading.mixerGreenOutGreenIn"] = (-200f, 200f, 100f),
        ["ColorGrading.mixerGreenOutBlueIn"] = (-200f, 200f, 0f),
        ["ColorGrading.mixerBlueOutRedIn"] = (-200f, 200f, 0f),
        ["ColorGrading.mixerBlueOutGreenIn"] = (-200f, 200f, 0f),
        ["ColorGrading.mixerBlueOutBlueIn"] = (-200f, 200f, 100f),
        ["DepthOfField.focusDistance"] = (0.1f, null, 10f),
        ["DepthOfField.aperture"] = (0.05f, 32f, 5.6f),
        ["DepthOfField.focalLength"] = (1f, 300f, 50f),
        ["Grain.intensity"] = (0f, 1f, 0f),
        ["Grain.size"] = (0.3f, 3f, 1f),
        ["Grain.lumContrib"] = (0f, 1f, 0.8f),
        ["ChromaticAberration.intensity"] = (0f, 1f, 0f),
        ["MotionBlur.shutterAngle"] = (0f, 360f, 270f),
        ["MotionBlur.sampleCount"] = (4f, 32f, 10f),

        ["volume:Bloom.threshold"] = (0f, null, 0.9f),
        ["volume:Bloom.intensity"] = (0f, null, 0f),
        ["volume:Bloom.scatter"] = (0f, 1f, 0.7f),
        ["volume:Bloom.clamp"] = (0f, null, 65472f),
        ["volume:Bloom.dirtIntensity"] = (0f, null, 0f),
        ["volume:ColorAdjustments.postExposure"] = (null, null, 0f),
        ["volume:ColorAdjustments.contrast"] = (-100f, 100f, 0f),
        ["volume:ColorAdjustments.hueShift"] = (-180f, 180f, 0f),
        ["volume:ColorAdjustments.saturation"] = (-100f, 100f, 0f),
        ["volume:WhiteBalance.temperature"] = (-100f, 100f, 0f),
        ["volume:WhiteBalance.tint"] = (-100f, 100f, 0f),
        ["volume:ColorLookup.contribution"] = (0f, 1f, 1f),
        ["volume:Vignette.intensity"] = (0f, 1f, 0f),
        ["volume:Vignette.smoothness"] = (0.01f, 1f, 0.2f),
        ["volume:FilmGrain.intensity"] = (0f, 1f, 0f),
        ["volume:FilmGrain.response"] = (0f, 1f, 0.8f),
        ["volume:ChromaticAberration.intensity"] = (0f, 1f, 0f),
        ["volume:LensDistortion.intensity"] = (-1f, 1f, 0f),
        ["volume:MotionBlur.intensity"] = (0f, 1f, 0.5f),
        ["volume:DepthOfField.focusDistance"] = (0.1f, null, 10f),
        ["volume:DepthOfField.aperture"] = (1f, 32f, 5.6f),
        ["volume:DepthOfField.focalLength"] = (1f, 300f, 50f),
        ["volume:DepthOfField.gaussianStart"] = (0f, null, 10f),
        ["volume:DepthOfField.gaussianEnd"] = (0f, null, 30f),
        ["volume:DepthOfField.gaussianMaxRadius"] = (0.5f, 1.5f, 1f),
    };

    public static void Fill(UnityPostParam param, string effect, bool volumeProfile)
    {
        if (!Known.TryGetValue((volumeProfile ? "volume:" : "") + effect + "." + param.Name, out var range))
            return;
        param.Min = range.Min;
        param.Max = range.Max;
        param.Default = range.Default;
    }
}
