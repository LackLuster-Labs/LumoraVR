// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Lumora.Audio;

namespace Lumora.Core.Audio;

// keep raw chain-thread samples until Finish and omit paused time rather than padding silence - xlinka
public sealed class VoiceRecorder : IDisposable
{
    // kept ahead of the first sample over the start threshold, so the first syllable isn't clipped -xlinka
    public const int PreRollFrames = 128;

    private static int _messages;
    private static AudioInput? _messageInput;

    private readonly object _gate = new();
    private readonly List<float[]> _chunks = new();
    private readonly int _channels;
    private readonly int _chunkFrames;
    private readonly long _maxFrames;
    private readonly float _threshold;
    private readonly bool _raw;
    private readonly bool _message;
    private readonly StereoSample[] _preRoll = new StereoSample[PreRollFrames];
    private readonly AudioSamplesHandler _handler;

    private int _preRollAt;
    private int _preRollCount;
    private bool _waitingForOnset;
    private long _frames;
    private int _chunkFill;
    private volatile bool _recording;
    private volatile bool _paused;
    private volatile bool _full;
    private bool _subscribed;

    // raw = the device as it is, else what voice chat sends, filtered and levelled
    // keepStereo holds both sides, folded back to one when they turn out the same
    // startThreshold = nothing is kept till a sample goes over it -xlinka
    public VoiceRecorder(AudioInput input, bool raw, bool keepStereo, double maxSeconds, float? startThreshold = null, bool isMessage = false)
    {
        Input = input ?? throw new ArgumentNullException(nameof(input));
        _raw = raw;
        _message = isMessage;
        _channels = keepStereo ? 2 : 1;
        SampleRate = System.Math.Max(8000, input.TargetSampleRate);
        _chunkFrames = SampleRate;
        _maxFrames = (long)System.Math.Max(1.0, maxSeconds * SampleRate);
        _threshold = startThreshold is > 0f ? startThreshold.Value : 0f;
        _waitingForOnset = _threshold > 0f;
        _handler = OnSamples;
    }

    public AudioInput Input { get; }

    public int SampleRate { get; }

    // what arrives while paused is dropped -xlinka
    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    // at the cap nothing more is kept, the owner finishes -xlinka
    public bool LimitReached => _full;

    public long Frames => Interlocked.Read(ref _frames);

    public double Seconds => Frames / (double)SampleRate;

    // a voice message is being recorded on this machine -xlinka
    public static bool MessageRecording => Volatile.Read(ref _messages) > 0;

    // and from this input, voice chat on the same microphone goes quiet meanwhile -xlinka
    public static bool IsRecordingMessageFrom(AudioInput? input)
        => input != null && MessageRecording && ReferenceEquals(Volatile.Read(ref _messageInput), input);

    public void Start()
    {
        if (_recording)
            throw new InvalidOperationException("already recording");
        _recording = true;
        if (_message)
        {
            Interlocked.Increment(ref _messages);
            Volatile.Write(ref _messageInput, Input);
        }
        if (_raw)
            Input.NewRawSamples += _handler;
        else
            Input.NewFilteredSamples += _handler;
        _subscribed = true;
    }

    public void Stop()
    {
        if (!_recording)
            return;
        _recording = false;
        if (_subscribed)
        {
            _subscribed = false;
            if (_raw)
                Input.NewRawSamples -= _handler;
            else
                Input.NewFilteredSamples -= _handler;
        }
        if (_message && Interlocked.Decrement(ref _messages) <= 0)
        {
            Volatile.Write(ref _messages, 0);
            Volatile.Write(ref _messageInput, null);
        }
    }

    // everything kept so far as one clip, null when nothing was. the recorder is empty after -xlinka
    public AudioClipData? Finish()
    {
        Stop();
        float[] samples;
        lock (_gate)
        {
            long frames = _frames;
            if (frames <= 0)
                return null;
            samples = new float[frames * _channels];
            long at = 0;
            int chunkLength = _chunkFrames * _channels;
            for (int i = 0; i < _chunks.Count; i++)
            {
                long left = samples.LongLength - at;
                int take = (int)System.Math.Min(left, chunkLength);
                Array.Copy(_chunks[i], 0, samples, at, take);
                at += take;
            }
            _chunks.Clear();
            _chunkFill = 0;
            Interlocked.Exchange(ref _frames, 0);
        }
        int channels = _channels;
        if (channels == 2 && SidesMatch(samples))
        {
            samples = ClipProcessing.ToMono(samples, 2);
            channels = 1;
        }
        return new AudioClipData(samples, channels, SampleRate);
    }

    // a recording as a file, Opus small enough to send or WAV as it was. voice tunes Opus for speech -xlinka
    public static (byte[] Bytes, string Extension) Encode(AudioClipData clip, RecordingFormat format, bool voice)
    {
        if (clip == null)
            throw new ArgumentNullException(nameof(clip));
        var samples = clip.Samples;
        int channels = clip.Channels;
        if (channels > 2)
        {
            samples = ClipProcessing.ToMono(samples, channels);
            channels = 1;
        }
        if (format == RecordingFormat.Wav)
            return (WavEncoder.Encode(samples, channels, clip.SampleRate, WavSampleFormat.Pcm16), ".wav");
        int bitrate = voice ? OggOpusEncoder.VoiceBitrate : channels == 2 ? OggOpusEncoder.MusicBitrate * 3 / 2 : OggOpusEncoder.MusicBitrate;
        return (OggOpusEncoder.Encode(samples, channels, clip.SampleRate, bitrate, music: !voice, lowComplexity: Engine.IsMobilePlatform), ".opus");
    }

    // VOICE CHAIN THREAD

    private void OnSamples(ReadOnlySpan<StereoSample> samples)
    {
        if (!_recording || _paused || _full || samples.IsEmpty)
            return;
        lock (_gate)
        {
            if (!_recording || _full)
                return;
            if (_waitingForOnset)
            {
                int onset = -1;
                for (int i = 0; i < samples.Length; i++)
                {
                    if (samples[i].AbsoluteAmplitude > _threshold)
                    {
                        onset = i;
                        break;
                    }
                }
                if (onset < 0)
                {
                    KeepPreRoll(samples);
                    return;
                }
                _waitingForOnset = false;
                int fromBuffer = System.Math.Min(onset, PreRollFrames);
                int fromRing = System.Math.Min(_preRollCount, PreRollFrames - fromBuffer);
                for (int i = _preRollCount - fromRing; i < _preRollCount; i++)
                    Append(_preRoll[(_preRollAt + i) % PreRollFrames]);
                samples = samples.Slice(onset - fromBuffer);
            }
            for (int i = 0; i < samples.Length && !_full; i++)
                Append(samples[i]);
        }
    }

    private void KeepPreRoll(ReadOnlySpan<StereoSample> samples)
    {
        int from = System.Math.Max(0, samples.Length - PreRollFrames);
        for (int i = from; i < samples.Length; i++)
        {
            if (_preRollCount < PreRollFrames)
            {
                _preRoll[(_preRollAt + _preRollCount) % PreRollFrames] = samples[i];
                _preRollCount++;
            }
            else
            {
                _preRoll[_preRollAt] = samples[i];
                _preRollAt = (_preRollAt + 1) % PreRollFrames;
            }
        }
    }

    private void Append(in StereoSample sample)
    {
        if (_frames >= _maxFrames)
        {
            _full = true;
            return;
        }
        if (_chunks.Count == 0 || _chunkFill >= _chunkFrames)
        {
            _chunks.Add(new float[_chunkFrames * _channels]);
            _chunkFill = 0;
        }
        var chunk = _chunks[^1];
        if (_channels == 1)
        {
            chunk[_chunkFill] = (sample.left + sample.right) * 0.5f;
        }
        else
        {
            chunk[_chunkFill * 2] = sample.left;
            chunk[_chunkFill * 2 + 1] = sample.right;
        }
        _chunkFill++;
        Interlocked.Increment(ref _frames);
        if (_frames >= _maxFrames)
            _full = true;
    }

    private static bool SidesMatch(float[] samples)
    {
        for (int i = 0; i + 1 < samples.Length; i += 2)
        {
            if (samples[i] != samples[i + 1])
                return false;
        }
        return true;
    }

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            _chunks.Clear();
            _chunkFill = 0;
            Interlocked.Exchange(ref _frames, 0);
        }
    }
}
