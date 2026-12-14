// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Script;

namespace Lumora.Core.Components.Audio;

// Rate is Hz; gain ranges from 1-Depth to 1. Spread=1 puts the two channels in opposite phases.
[ComponentCategory("Audio")]
public class TremoloEffect : AudioEffect
{
    [Range(TremoloSettings.MinRate, TremoloSettings.MaxRate, "0.00", exponential: true)]
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> Rate;

    [Range(TremoloSettings.MinDepth, TremoloSettings.MaxDepth, "0.00")]
    public readonly Sync<float> Depth;

    [Range(TremoloSettings.MinSpread, TremoloSettings.MaxSpread, "0.00")]
    public readonly Sync<float> Spread;

    public TremoloEffect()
    {
        Rate = new Sync<float>(this, TremoloSettings.DefaultRate);
        Depth = new Sync<float>(this, TremoloSettings.DefaultDepth);
        Spread = new Sync<float>(this, TremoloSettings.DefaultSpread);
    }

    // raw field values, the filter clamps them
    public TremoloSettings Settings => new()
    {
        Rate = Rate.Value,
        Depth = Depth.Value,
        Spread = Spread.Value,
    };

    protected override IAudioDspFilter CreateFilter() => new TremoloFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((TremoloFilter)filter).Settings = Settings;
}
