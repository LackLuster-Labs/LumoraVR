// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Script;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class FlangerEffect : AudioEffect
{
    [Range(FlangerSettings.MinRate, FlangerSettings.MaxRate, "0.00", exponential: true)]
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> Rate;

    [Range(FlangerSettings.MinDepth, FlangerSettings.MaxDepth, "0.00")]
    [Quantity(typeof(TimeKind), "ms", Stored = "ms")]
    public readonly Sync<float> Depth;

    [Range(FlangerSettings.MinDelay, FlangerSettings.MaxDelay, "0.00")]
    [Quantity(typeof(TimeKind), "ms", Stored = "ms")]
    public readonly Sync<float> Delay;

    [Range(FlangerSettings.MinFeedback, FlangerSettings.MaxFeedback, "0.00")]
    public readonly Sync<float> Feedback;

    [Range(FlangerSettings.MinSpread, FlangerSettings.MaxSpread, "0.00")]
    public readonly Sync<float> Spread;

    [Range(FlangerSettings.MinMix, FlangerSettings.MaxMix, "0.00")]
    public readonly Sync<float> Mix;

    public FlangerEffect()
    {
        Rate = new Sync<float>(this, FlangerSettings.DefaultRate);
        Depth = new Sync<float>(this, FlangerSettings.DefaultDepth);
        Delay = new Sync<float>(this, FlangerSettings.DefaultDelay);
        Feedback = new Sync<float>(this, FlangerSettings.DefaultFeedback);
        Spread = new Sync<float>(this, FlangerSettings.DefaultSpread);
        Mix = new Sync<float>(this, FlangerSettings.DefaultMix);
    }

    // raw field values, the filter clamps them
    public FlangerSettings Settings => new()
    {
        Rate = Rate.Value,
        Depth = Depth.Value,
        Delay = Delay.Value,
        Feedback = Feedback.Value,
        Spread = Spread.Value,
        Mix = Mix.Value,
    };

    protected override IAudioDspFilter CreateFilter() => new FlangerFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((FlangerFilter)filter).Settings = Settings;
}
