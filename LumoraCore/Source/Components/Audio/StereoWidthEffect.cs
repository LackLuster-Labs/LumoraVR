// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;

namespace Lumora.Core.Components.Audio;

// 0 = mono, 1 = untouched, 2 doubles the side difference. mono sum always equals the input
[ComponentCategory("Audio")]
public class StereoWidthEffect : AudioEffect
{
    [Range(StereoWidthSettings.MinWidth, StereoWidthSettings.MaxWidth, "0.00")]
    public readonly Sync<float> Width;

    public StereoWidthEffect()
    {
        Width = new Sync<float>(this, StereoWidthSettings.DefaultWidth);
    }

    // raw field value, the filter clamps it
    public StereoWidthSettings Settings => new() { Width = Width.Value };

    protected override IAudioDspFilter CreateFilter() => new StereoWidthFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((StereoWidthFilter)filter).Settings = Settings;
}
