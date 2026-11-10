// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class AudioEffectBlend : AudioEffect
{
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> BlendWeight;

    public readonly SyncRef<AudioEffect> Effect;

    public AudioEffectBlend()
    {
        BlendWeight = new Sync<float>(this, 1f);
        Effect = new SyncRef<AudioEffect>(this);
    }

    protected override IAudioDspFilter CreateFilter() => new BlendFilter();

    protected override void ApplySettings(IAudioDspFilter filter) => ((BlendFilter)filter).Weight = BlendWeight.Value;

    internal void BindNested(IAudioDspFilter? nested) => ((BlendFilter)Filter).Nested = nested;

    internal void BindNested(int pair, IAudioDspFilter? nested) => ((BlendFilter)PairFilter(pair)).Nested = nested;

    internal bool HasNested => ((BlendFilter)Filter).Nested != null;
}
