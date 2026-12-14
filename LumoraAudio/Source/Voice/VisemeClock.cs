// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// world thread only. never runs backwards, a cursor more than a second behind it is a new ring and restarts it -xlinka
public sealed class VisemeClock
{
    // longer than the mixer ever goes between reads of a playing stream
    private const double IdleSeconds = 0.05;

    // anything past this is a broken number, not a real device
    private const double MaxLatencySeconds = 2.0;

    private bool _started;
    private long _heard;
    private long _cursor;
    private long _anchor;
    private double _anchorTime;
    private double _time;
    private double _idle;

    public long Heard => _heard;

    // nothing new heard for IdleSeconds, the voice stopped or nothing plays it
    public bool IsIdle => _started && _idle >= IdleSeconds;

    // cursor = the stream's read index, latencySeconds = mixer read to heard
    public long Update(long cursor, double latencySeconds, int sampleRate, double deltaSeconds)
    {
        if (!(deltaSeconds > 0.0))
            deltaSeconds = 0.0;
        if (!(latencySeconds > 0.0))
            latencySeconds = 0.0;
        else if (latencySeconds > MaxLatencySeconds)
            latencySeconds = MaxLatencySeconds;
        if (sampleRate <= 0)
            sampleRate = AudioSimulator.DefaultSampleRate;

        _time += deltaSeconds;

        long estimate;
        if (!_started || cursor != _cursor)
        {
            estimate = cursor - (long)(latencySeconds * sampleRate);
            _cursor = cursor;
            _anchor = estimate;
            _anchorTime = _time;
        }
        else
        {
            estimate = System.Math.Min(cursor, _anchor + (long)((_time - _anchorTime) * sampleRate));
        }

        if (!_started || estimate < _heard - sampleRate)
        {
            _started = true;
            _heard = estimate;
            _idle = 0.0;
            return _heard;
        }

        if (estimate > _heard)
        {
            _heard = estimate;
            _idle = 0.0;
        }
        else
        {
            _idle += deltaSeconds;
        }
        return _heard;
    }

    public void Reset()
    {
        _started = false;
        _heard = 0L;
        _cursor = 0L;
        _anchor = 0L;
        _anchorTime = 0.0;
        _time = 0.0;
        _idle = 0.0;
    }
}
