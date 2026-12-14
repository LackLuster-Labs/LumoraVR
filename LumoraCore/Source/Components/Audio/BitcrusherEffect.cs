// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Script;

namespace Lumora.Core.Components.Audio;

// samples rounded to Bits and held at Rate Hz, aliasing and all. Mix 0 dry, 1 fully crushed
[ComponentCategory("Audio")]
public class BitcrusherEffect : AudioEffect
{
    [Range(BitcrusherSettings.MinBits, BitcrusherSettings.MaxBits, "0.0")]
    public readonly Sync<float> Bits;

    [Range(BitcrusherSettings.MinRate, BitcrusherSettings.MaxRate, "0", exponential: true)]
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> Rate;

    [Range(BitcrusherSettings.MinMix, BitcrusherSettings.MaxMix, "0.00")]
    public readonly Sync<float> Mix;

    public BitcrusherEffect()
    {
        Bits = new Sync<float>(this, BitcrusherSettings.DefaultBits);
        Rate = new Sync<float>(this, BitcrusherSettings.DefaultRate);
        Mix = new Sync<float>(this, BitcrusherSettings.DefaultMix);
    }

    // raw field values, the filter clamps them
    public BitcrusherSettings Settings => new()
    {
        Bits = Bits.Value,
        Rate = Rate.Value,
        Mix = Mix.Value,
    };

    protected override IAudioDspFilter CreateFilter() => new BitcrusherFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((BitcrusherFilter)filter).Settings = Settings;
}
