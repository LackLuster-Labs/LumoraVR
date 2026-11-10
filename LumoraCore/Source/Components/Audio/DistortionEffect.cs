// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Script;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class DistortionEffect : AudioEffect
{
    public readonly Sync<DistortionCurve> Curve;

    [Range(DistortionSettings.MinDrive, DistortionSettings.MaxDrive, "0.0")]
    public readonly Sync<float> Drive;

    [Range(DistortionSettings.MinTone, DistortionSettings.MaxTone, "0", exponential: true)]
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> Tone;

    [Range(DistortionSettings.MinLevel, DistortionSettings.MaxLevel, "0.0")]
    public readonly Sync<float> Level;

    [Range(DistortionSettings.MinMix, DistortionSettings.MaxMix, "0.00")]
    public readonly Sync<float> Mix;

    public readonly Sync<DistortionOversampling> Oversampling;

    public DistortionEffect()
    {
        Curve = new Sync<DistortionCurve>(this, DistortionSettings.DefaultCurve);
        Drive = new Sync<float>(this, DistortionSettings.DefaultDrive);
        Tone = new Sync<float>(this, DistortionSettings.DefaultTone);
        Level = new Sync<float>(this, DistortionSettings.DefaultLevel);
        Mix = new Sync<float>(this, DistortionSettings.DefaultMix);
        Oversampling = new Sync<DistortionOversampling>(this, DistortionSettings.DefaultOversampling);
    }

    // raw field values, the filter clamps them
    public DistortionSettings Settings => new()
    {
        Curve = Curve.Value,
        Drive = Drive.Value,
        Tone = Tone.Value,
        Level = Level.Value,
        Mix = Mix.Value,
        Oversampling = Oversampling.Value,
    };

    protected override IAudioDspFilter CreateFilter() => new DistortionFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((DistortionFilter)filter).Settings = Settings;
}
