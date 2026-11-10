// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Script;

namespace Lumora.Core.Components.Audio;

// brickwall, nothing leaves above the ceiling in dBFS, a peak that would gets ramped down over the 5 ms before it not
// clipped. 5 ms is also the latency
// release is a time constant in ms, InputGain pushes a quiet source up before limiting
[ComponentCategory("Audio")]
public class LimiterEffect : AudioEffect
{
    [Range(LimiterSettings.MinCeiling, LimiterSettings.MaxCeiling, "0.0")]
    public readonly Sync<float> Ceiling;

    [Range(LimiterSettings.MinRelease, LimiterSettings.MaxRelease, "0", exponential: true)]
    [Quantity(typeof(TimeKind), "ms", Stored = "ms")]
    public readonly Sync<float> Release;

    [Range(LimiterSettings.MinInputGain, LimiterSettings.MaxInputGain, "0.0")]
    public readonly Sync<float> InputGain;

    public LimiterEffect()
    {
        Ceiling = new Sync<float>(this, LimiterSettings.DefaultCeiling);
        Release = new Sync<float>(this, LimiterSettings.DefaultRelease);
        InputGain = new Sync<float>(this, LimiterSettings.DefaultInputGain);
    }

    // raw field values, the filter clamps them
    public LimiterSettings Settings => new()
    {
        Ceiling = Ceiling.Value,
        Release = Release.Value,
        InputGain = InputGain.Value,
    };

    protected override IAudioDspFilter CreateFilter() => new LimiterFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((LimiterFilter)filter).Settings = Settings;
}
