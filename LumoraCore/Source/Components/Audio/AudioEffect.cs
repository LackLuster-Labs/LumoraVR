// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public abstract class AudioEffect : Component
{
    private IAudioDspFilter? _filter;

    public IAudioDspFilter Filter
    {
        get
        {
            if (_filter == null)
            {
                _filter = CreateFilter();
                ApplySettings(_filter);
            }
            return _filter;
        }
    }

    // inactive effects drop out of every chain on the next frame
    public bool IsEffectActive => !IsDestroyed && Enabled.Value && Slot != null && Slot.IsActive;

    // PAIRS
    // past stereo the chain runs once per pair of speakers, and a filter keeps one stream's state, so every pair past
    // the front one gets a filter of its own, set the same way. pair 0 is Filter itself -xlinka
    private IAudioDspFilter?[]? _pairs;

    public IAudioDspFilter PairFilter(int pair)
    {
        if (pair <= 0)
            return Filter;
        _pairs ??= new IAudioDspFilter?[WideSample.MaxChannels];
        pair = System.Math.Min(pair, _pairs.Length - 1);
        var filter = _pairs[pair];
        if (filter == null)
        {
            filter = CreatePairFilter();
            ApplySettings(filter);
            _pairs[pair] = filter;
        }
        return filter;
    }

    // pair filters created so far
    protected System.Collections.Generic.IEnumerable<IAudioDspFilter> PairFilters
    {
        get
        {
            if (_pairs == null)
                yield break;
            for (int i = 1; i < _pairs.Length; i++)
            {
                if (_pairs[i] is { } filter)
                    yield return filter;
            }
        }
    }

    protected virtual IAudioDspFilter CreatePairFilter() => CreateFilter();

    protected abstract IAudioDspFilter CreateFilter();

    // world thread. filter glides to the values itself
    protected abstract void ApplySettings(IAudioDspFilter filter);

    protected static int MixerSampleRate
        => Engine.Current?.AudioSystem?.Simulator.SampleRate ?? AudioSimulator.DefaultSampleRate;

    public override void OnChanges()
    {
        base.OnChanges();
        if (_filter != null && !IsDestroyed)
            ApplySettings(_filter);
        if (_pairs != null && !IsDestroyed)
        {
            for (int i = 1; i < _pairs.Length; i++)
            {
                if (_pairs[i] is { } pair)
                    ApplySettings(pair);
            }
        }
    }
}
