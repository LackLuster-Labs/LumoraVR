// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Script;

namespace Lumora.Core.Components.Audio;

// Rate is Hz; Depth=1 reaches hard left/right. Constant-power panning adds to the room position.
[ComponentCategory("Audio")]
public class AutoPanEffect : AudioEffect
{
    [Range(AutoPanSettings.MinRate, AutoPanSettings.MaxRate, "0.00", exponential: true)]
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> Rate;

    [Range(AutoPanSettings.MinDepth, AutoPanSettings.MaxDepth, "0.00")]
    public readonly Sync<float> Depth;

    public AutoPanEffect()
    {
        Rate = new Sync<float>(this, AutoPanSettings.DefaultRate);
        Depth = new Sync<float>(this, AutoPanSettings.DefaultDepth);
    }

    // raw field values, the filter clamps them
    public AutoPanSettings Settings => new()
    {
        Rate = Rate.Value,
        Depth = Depth.Value,
    };

    protected override IAudioDspFilter CreateFilter() => new AutoPanFilter(MixerSampleRate, Settings);

    protected override void ApplySettings(IAudioDspFilter filter) => ((AutoPanFilter)filter).Settings = Settings;
}
