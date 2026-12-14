// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

public sealed class FlangerFilter : IAudioDspFilter, IAudioTailFilter
{
    private readonly StagedSettings<FlangerSettings> _settings;
    private readonly ModulatedDelay _engine = new();
    private volatile bool _enabled = true;
    private volatile bool _resetRequested;
    private int _sampleRate;
    private bool _primed;

    public FlangerFilter()
        : this(AudioSimulator.DefaultSampleRate, FlangerSettings.Default)
    {
    }

    public FlangerFilter(int sampleRate, in FlangerSettings settings)
    {
        _settings = new StagedSettings<FlangerSettings>(settings.Clamped());
        Configure(sampleRate > 0 ? sampleRate : AudioSimulator.DefaultSampleRate);
    }

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public FlangerSettings Settings
    {
        get => _settings.Value;
        set => _settings.Write(value.Clamped());
    }

    public int SampleRate => _sampleRate;

    public bool HasTail => _engine.HasTail;

    public void Reset() => _resetRequested = true;

    public void Process(Span<StereoSample> buffer, int sampleRate)
    {
        if (buffer.IsEmpty)
            return;
        if (sampleRate > 0 && sampleRate != _sampleRate)
            Configure(sampleRate);
        if (_resetRequested)
        {
            _resetRequested = false;
            _settings.Take();
            Retarget();
            _engine.Clear();
        }
        if (_settings.Take())
        {
            Retarget();
            if (!_primed)
                _engine.Snap();
        }
        _primed = true;
        SampleBuffers.Sanitize(buffer);
        _engine.Process(buffer);
    }

    private void Configure(int sampleRate)
    {
        _sampleRate = sampleRate;
        _engine.Configure(sampleRate, FlangerSettings.MaxDelay + FlangerSettings.MaxDepth);
        Retarget();
        _engine.Snap();
    }

    // sweep runs Delay to Delay + Depth, Depth / 2 either side of the middle
    private void Retarget()
    {
        ref readonly FlangerSettings s = ref _settings.Current;
        _engine.SetTargets(s.Rate, s.Delay + 0.5 * s.Depth, 0.5 * s.Depth, s.Feedback, 0.5 * s.Spread, s.Mix);
    }
}
