// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Audio;

// one writer one reader. copied at top of render because a world-thread poll of the monitor misses or repeats blocks
// at top of render peak still describes the previous render. zero peak writes silence not the stale block
// background state comes from the render before, a returning world flips its space on between renders, ordering here
// is a right pain -xlinka
public sealed class OutputMonitorTap : IDisposable
{
    public const int DefaultCapacity = 16384;

    private const int MonitorLength = 1024;

    private readonly AudioSimulator _simulator;
    private readonly Action<AudioSimulator> _onRender;
    private readonly StereoSample[] _ring;
    private readonly StereoSample[] _block = new StereoSample[MonitorLength];
    private readonly int _mask;
    private AudioOutputVoice? _voice;
    private AudioOutputVoice? _lastVoice;
    private bool _wasActive;
    private long _written;
    private long _read;
    private long _dropped;
    private bool _disposed;

    public OutputMonitorTap(AudioSimulator simulator, int capacity = DefaultCapacity)
    {
        _simulator = simulator ?? throw new ArgumentNullException(nameof(simulator));
        int size = 1024;
        while (size < capacity)
            size <<= 1;
        _ring = new StereoSample[size];
        _mask = size - 1;
        _onRender = OnRender;
        _simulator.RenderStarted += _onRender;
    }

    public AudioSimulator Simulator => _simulator;

    public int Capacity => _ring.Length;

    // set from the reader's thread, the audio thread picks it up next render
    public AudioOutputVoice? Voice
    {
        get => Volatile.Read(ref _voice);
        set => Volatile.Write(ref _voice, value);
    }

    // samples the reader missed by falling a whole ring behind
    public long Dropped => Interlocked.Read(ref _dropped);

    public int Pending => (int)Math.Min(_ring.Length, Volatile.Read(ref _written) - _read);

    // reader's thread
    public int Read(Span<StereoSample> destination)
    {
        long written = Volatile.Read(ref _written);
        long start = _read;
        if (written - start > _ring.Length)
        {
            Interlocked.Add(ref _dropped, written - _ring.Length - start);
            start = written - _ring.Length;
        }
        int count = (int)Math.Min(written - start, destination.Length);
        for (int i = 0; i < count; i++)
            destination[i] = _ring[(int)((start + i) & _mask)];

        // anything the writer lapped during the copy may be half old half new, drop it
        long safe = Volatile.Read(ref _written) - _ring.Length;
        if (safe > start)
        {
            int torn = (int)Math.Min(count, safe - start);
            Interlocked.Add(ref _dropped, torn);
            destination.Slice(torn, count - torn).CopyTo(destination);
            count -= torn;
            start += torn;
        }
        _read = start + count;
        return count;
    }

    // reader's thread, drops everything unread
    public void Skip() => _read = Volatile.Read(ref _written);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _simulator.RenderStarted -= _onRender;
        Volatile.Write(ref _voice, null);
    }

    private void OnRender(AudioSimulator simulator)
    {
        try
        {
            var voice = Volatile.Read(ref _voice);
            if (voice == null)
            {
                _lastVoice = null;
                return;
            }
            bool active = voice.Space.IsActive;
            bool wasActive = ReferenceEquals(voice, _lastVoice) ? _wasActive : active;
            _lastVoice = voice;
            _wasActive = active;
            int frame = Math.Min(Math.Max(1, simulator.FrameSize), MonitorLength);
            if (!wasActive || voice.LastPeakAmplitude <= 0f)
            {
                Silence(frame);
                return;
            }
            int count = voice.CopyMonitor(_block);
            if (count <= 0)
            {
                Silence(frame);
                return;
            }
            Put(_block.AsSpan(0, count));
        }
        catch
        {
            // a throwing handler stops every handler after it, this one never throws
        }
    }

    private void Silence(int count)
    {
        _block.AsSpan(0, count).Clear();
        Put(_block.AsSpan(0, count));
    }

    private void Put(ReadOnlySpan<StereoSample> samples)
    {
        long at = _written;
        int start = (int)(at & _mask);
        int first = Math.Min(samples.Length, _ring.Length - start);
        samples.Slice(0, first).CopyTo(_ring.AsSpan(start));
        if (first < samples.Length)
            samples.Slice(first).CopyTo(_ring);
        Volatile.Write(ref _written, at + samples.Length);
    }
}
