// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// a subset of a wider than stereo capture's channels as its own input, same device
// one channel plays in both ears, two as a pair, more fold down by their speakers -xlinka
public sealed class AudioChannelPick : IAudioEndpointInput, IAudioEndpointDetail
{
    private readonly IAudioDeviceInput _device;
    private readonly IAudioChannelCapture _channels;
    private readonly object _gate = new();
    private StereoSample[] _buffer = Array.Empty<StereoSample>();
    private float[] _fold = Array.Empty<float>();
    private int _foldFor = -1;
    private bool _started;

    public AudioChannelPick(IAudioDeviceInput device, int firstChannel, int channelCount)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _channels = device as IAudioChannelCapture ?? throw new ArgumentException("the device has no channels to pick", nameof(device));
        FirstChannel = Math.Max(0, firstChannel);
        ChannelCount = Math.Max(0, channelCount);
    }

    public int FirstChannel { get; }

    // 0 runs to the last channel
    public int ChannelCount { get; }

    public string Name => _device.Name;
    public string DeviceId => $"{_device.DeviceId}#{FirstChannel}+{ChannelCount}";
    public int SampleRate => _device.SampleRate;
    public bool IsSystemDefault => false;
    public bool IsCapturing => _started;
    public AudioEndpointKind Kind => (_device as IAudioEndpointInput)?.Kind ?? AudioEndpointKind.Capture;
    public string? ReadsBackOutput => (_device as IAudioEndpointDetail)?.ReadsBackOutput;
    public bool IsPhysicalInput => (_device as IAudioEndpointDetail)?.IsPhysicalInput ?? Kind == AudioEndpointKind.Capture;

    public event AudioSamplesHandler? SamplesCaptured;

    public void Start()
    {
        lock (_gate)
        {
            if (_started)
                return;
            _started = true;
            _channels.ChannelsCaptured += OnChannels;
            _channels.AddChannelReader();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_started)
                return;
            _started = false;
            _channels.ChannelsCaptured -= OnChannels;
            _channels.RemoveChannelReader();
        }
    }

    // CAPTURE THREAD
    private void OnChannels(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 0)
            return;
        int frames = interleaved.Length / channels;
        if (frames <= 0)
            return;
        int first = Math.Min(FirstChannel, channels - 1);
        int count = ChannelCount > 0 ? Math.Min(ChannelCount, channels - first) : channels - first;
        if (_buffer.Length < frames)
            _buffer = new StereoSample[Math.Max(frames, _buffer.Length * 2)];
        var target = _buffer.AsSpan(0, frames);

        if (count == 1)
        {
            for (int i = 0, at = first; i < frames; i++, at += channels)
                target[i] = new StereoSample(interleaved[at]);
        }
        else if (count == 2)
        {
            for (int i = 0, at = first; i < frames; i++, at += channels)
                target[i] = new StereoSample(interleaved[at], interleaved[at + 1]);
        }
        else
        {
            int folded = Math.Min(count, WideSample.MaxChannels);
            if (_foldFor != channels)
            {
                var picked = AudioChannelMap.Carried(Math.Min(channels, WideSample.MaxChannels), _channels.ChannelMask, first, folded, out _, out _);
                _fold = new float[2 * picked.ChannelCount];
                AudioChannelMap.FoldToStereo(picked, _fold);
                _foldFor = channels;
            }
            folded = _fold.Length / 2;
            for (int i = 0, at = first; i < frames; i++, at += channels)
            {
                float left = 0f;
                float right = 0f;
                for (int c = 0; c < folded; c++)
                {
                    float s = interleaved[at + c];
                    left += s * _fold[c];
                    right += s * _fold[folded + c];
                }
                target[i] = new StereoSample(left, right);
            }
        }
        SamplesCaptured?.Invoke(target);
    }
}
