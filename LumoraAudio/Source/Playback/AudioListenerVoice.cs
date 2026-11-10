// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Audio;

// only listeners bound to a device make sound, unbound ones still mix so CurrentBuffer can be read back as a source -xlinka
public sealed class AudioListenerVoice
{
    internal AudioListenerVoice(AudioSpace space)
    {
        Space = space;
        _frame = System.Math.Max(1, space.Simulator.FrameSize);
        _wet = new StereoSample[_frame];
        _dry = new StereoSample[_frame];
    }

    private readonly object _paramLock = new object();
    private readonly List<IAudioDspFilter> _stagedEffects = new List<IAudioDspFilter>();
    private readonly List<IAudioDspFilter> _effects = new List<IAudioDspFilter>();

    private AudioListenerParams _staged = AudioListenerParams.Default;
    private AudioListenerParams _current = AudioListenerParams.Default;
    private bool _paramsDirty;
    private bool _effectsDirty;
    private StereoSample[] _wet;
    private StereoSample[] _dry;
    private int _frame;

    // past stereo the mix is the device's speakers interleaved, the stereo pair above goes to the stream
    private IAudioDspFilter[][] _stagedPairEffects = Array.Empty<IAudioDspFilter[]>();
    private IAudioDspFilter[][] _pairEffects = Array.Empty<IAudioDspFilter[]>();
    private AudioSpeakerLayout _bus = AudioSpeakerLayout.Stereo;
    private bool _surround;
    private float[] _wetBus = Array.Empty<float>();
    private float[] _dryBus = Array.Empty<float>();
    private StereoSample[] _pairScratch = Array.Empty<StereoSample>();
    private readonly float[] _streamFold = new float[2 * WideSample.MaxChannels];
    private AudioSpeakerLayout? _streamFoldFor;

    public AudioSpace Space { get; }
    public bool IsBoundToDevice => Device != null;
    public AudioDeviceOutput? Device { get; private set; }
    public AudioDeviceOutput? Stream { get; private set; }

    public void Update(in AudioListenerParams parameters)
    {
        lock (_paramLock)
        {
            _staged = parameters;
            _paramsDirty = true;
        }
    }

    // reference write is atomic and nothing reads it twice a frame, so the bind is immediate and Device reads back straight away
    public void BindToDevice(AudioDeviceOutput? device) => Device = device;

    public void BindToStream(AudioDeviceOutput? stream) => Stream = stream;

    // effect chain on this listener's mix in order, null or empty = dry
    public void SetEffects(IReadOnlyList<IAudioDspFilter>? effects)
    {
        lock (_paramLock)
        {
            _stagedEffects.Clear();
            if (effects != null)
            {
                for (int i = 0; i < effects.Count; i++)
                {
                    IAudioDspFilter filter = effects[i];
                    if (filter != null) _stagedEffects.Add(filter);
                }
            }
            _effectsDirty = true;
        }
    }

    // past stereo the chain runs once per speaker pair, each with its own filters
    // pair 0 is the front pair on SetEffects' chain so going surround keeps its state
    // these are the rest in the layout's EffectPairs order, no chain = dry
    public void SetPairEffects(int pair, IReadOnlyList<IAudioDspFilter>? effects)
    {
        if (pair <= 0 || pair >= WideSample.MaxChannels)
            return;
        IAudioDspFilter[] chain = CopyChain(effects);
        lock (_paramLock)
        {
            var staged = new IAudioDspFilter[Math.Max(_stagedPairEffects.Length, pair + 1)][];
            for (int i = 0; i < staged.Length; i++)
                staged[i] = i < _stagedPairEffects.Length ? _stagedPairEffects[i] : Array.Empty<IAudioDspFilter>();
            staged[pair] = chain;
            _stagedPairEffects = staged;
            _effectsDirty = true;
        }
    }

    // how many effect pairs this ear runs, one on stereo
    public int EffectPairCount => Device?.Layout is { IsSurround: true } layout ? layout.EffectPairs.Length : 1;

    internal static IAudioDspFilter[] CopyChain(IReadOnlyList<IAudioDspFilter>? effects)
    {
        int count = 0;
        if (effects != null)
        {
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] != null) count++;
            }
        }
        if (count == 0)
            return Array.Empty<IAudioDspFilter>();
        var chain = new IAudioDspFilter[count];
        int at = 0;
        for (int i = 0; at < count; i++)
        {
            if (effects![i] != null) chain[at++] = effects[i];
        }
        return chain;
    }

    // last rendered frame, audio thread owned. only valid from a source's Read in the same render
    public ReadOnlySpan<StereoSample> CurrentBuffer
    {
        get
        {
            // array and length are two reads and a frame-size change in between can overrun the new buffer, so clamp
            // the bloody thing
            StereoSample[] buffer = _wet;
            int count = _frame;
            return new ReadOnlySpan<StereoSample>(buffer, 0, count < buffer.Length ? count : buffer.Length);
        }
    }

    internal ref readonly AudioListenerParams CurrentParams => ref _current;

    internal void ApplyStaged()
    {
        lock (_paramLock)
        {
            if (_paramsDirty)
            {
                _current = _staged;
                _paramsDirty = false;
            }
            if (_effectsDirty)
            {
                _effects.Clear();
                for (int i = 0; i < _stagedEffects.Count; i++) _effects.Add(_stagedEffects[i]);
                _pairEffects = _stagedPairEffects;
                _effectsDirty = false;
            }
        }
    }

    internal void EnsureBuffers(int frameSize)
    {
        int size = System.Math.Max(1, frameSize);
        if (_wet.Length == size)
        {
            _frame = size;
            return;
        }
        _wet = new StereoSample[size];
        _dry = new StereoSample[size];
        _frame = size;
    }

    internal void BeginFrame(int frame)
    {
        _frame = frame;
        Array.Clear(_wet, 0, frame);
        Array.Clear(_dry, 0, frame);
        // only a listener on a device mixes for its speakers, everything else stays stereo
        AudioDeviceOutput? device = Device;
        _surround = device != null && device.IsSurround;
        if (!_surround)
            return;
        _bus = device!.Layout;
        int size = frame * _bus.ChannelCount;
        if (_wetBus.Length < size)
        {
            _wetBus = new float[size];
            _dryBus = new float[size];
        }
        Array.Clear(_wetBus, 0, size);
        Array.Clear(_dryBus, 0, size);
    }

    internal Span<StereoSample> WetBuffer(int frame) => _wet.AsSpan(0, frame);

    internal Span<StereoSample> DryBuffer(int frame) => _dry.AsSpan(0, frame);

    internal bool IsSurround => _surround;

    internal AudioSpeakerLayout Bus => _surround ? _bus : AudioSpeakerLayout.Stereo;

    // mix as interleaved floats, stride = bus channel count
    internal Span<float> WetChannels(int frame)
        => _surround ? _wetBus.AsSpan(0, frame * _bus.ChannelCount) : MemoryMarshal.Cast<StereoSample, float>(_wet.AsSpan(0, frame));

    internal Span<float> DryChannels(int frame)
        => _surround ? _dryBus.AsSpan(0, frame * _bus.ChannelCount) : MemoryMarshal.Cast<StereoSample, float>(_dry.AsSpan(0, frame));

    private void FinishSurround(int sampleRate, int frame)
    {
        int channels = _bus.ChannelCount;
        Span<float> wet = _wetBus.AsSpan(0, frame * channels);
        var pairs = _bus.EffectPairs;
        for (int p = 0; p < pairs.Length; p++)
        {
            IAudioDspFilter[]? chain = p == 0 ? null : p < _pairEffects.Length ? _pairEffects[p] : null;
            int count = p == 0 ? _effects.Count : chain?.Length ?? 0;
            if (count == 0)
                continue;
            if (_pairScratch.Length < frame)
                _pairScratch = new StereoSample[frame];
            Span<StereoSample> pair = _pairScratch.AsSpan(0, frame);
            var (left, right) = pairs[p];
            SurroundBus.TakePair(wet, channels, left, right, pair);
            for (int i = 0; i < count; i++)
            {
                IAudioDspFilter filter = p == 0 ? _effects[i] : chain![i];
                bool enabled;
                try { enabled = filter.Enabled; }
                catch { enabled = false; }
                if (!enabled) continue;
                try
                {
                    filter.Process(pair, sampleRate);
                }
                catch
                {
                    // a filter that threw left the buffer in fuck knows what state, silence beats noise
                    pair.Clear();
                    break;
                }
            }
            SurroundBus.PutPair(wet, channels, left, right, pair);
        }

        Span<float> dry = _dryBus.AsSpan(0, frame * channels);
        for (int i = 0; i < wet.Length; i++) wet[i] += dry[i];
        SampleBuffers.Sanitize(wet);

        AudioDeviceOutput? device = Device;
        if (device != null && device.IsSurround && ReferenceEquals(device.Layout, _bus))
        {
            Span<float> mix = device.SurroundMix.AsSpan(0, wet.Length);
            for (int i = 0; i < wet.Length; i++) mix[i] += wet[i];
        }

        // stereo fold for the stream and anything reading this listener back
        if (!ReferenceEquals(_streamFoldFor, _bus))
        {
            AudioChannelMap.FoldToStereo(_bus, _streamFold);
            _streamFoldFor = _bus;
        }
        SurroundBus.Fold(wet, channels, channels, _streamFold, _wet.AsSpan(0, frame));
        AudioDeviceOutput? stream = Stream;
        if (stream != null)
        {
            SampleBuffers.Mix(stream.Mix.AsSpan(0, frame), _wet.AsSpan(0, frame), 1f);
        }
    }

    internal void FinishFrame(int sampleRate, int frame)
    {
        if (_surround)
        {
            FinishSurround(sampleRate, frame);
            return;
        }

        Span<StereoSample> wet = _wet.AsSpan(0, frame);
        for (int i = 0; i < _effects.Count; i++)
        {
            IAudioDspFilter filter = _effects[i];
            bool enabled;
            try { enabled = filter.Enabled; }
            catch { enabled = false; }
            if (!enabled) continue;
            try
            {
                filter.Process(wet, sampleRate);
            }
            catch
            {
                // a filter that threw left the buffer in fuck knows what state, silence beats noise
                wet.Clear();
                break;
            }
        }

        Span<StereoSample> dry = _dry.AsSpan(0, frame);
        for (int i = 0; i < frame; i++) wet[i] = wet[i].Add(dry[i]);

        SampleBuffers.Sanitize(wet);

        AudioDeviceOutput? device = Device;
        if (device != null)
        {
            SampleBuffers.Mix(device.Mix.AsSpan(0, frame), wet, 1f);
        }
        AudioDeviceOutput? stream = Stream;
        if (stream != null)
        {
            SampleBuffers.Mix(stream.Mix.AsSpan(0, frame), wet, 1f);
        }
    }
}
