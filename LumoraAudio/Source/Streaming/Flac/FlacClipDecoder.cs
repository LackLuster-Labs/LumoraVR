// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// native FLAC read frame by frame. frames stand alone so the frame holding a seek target decodes exactly like in a
// straight read and the read starts inside it
// every frame header has its timeline position, a gap before the next good frame from damage or a failed CRC plays as
// silence of its own length and nothing after moves
// a seek uses the seek table if there is one, narrows the bytes down by checked frames, then reads on over the last
// few KB -xlinka
internal sealed class FlacClipDecoder : ClipDecoder
{
    // a seek at most this many blocks past the read position reads on instead of searching
    private const int ReadOnBlocks = 4;
    // a search stops narrowing at this many bytes and reads on from there
    private const long WalkBytes = 1 << 16;
    private const int MaxSteps = 64;

    private readonly Stream _stream;
    private readonly FlacLayout _layout;
    private readonly FlacByteWindow _window;
    private readonly FlacFrameDecoder _frame;
    private readonly int _channels;
    private readonly int _block;

    private long _position;
    // where the frame after the held one starts, and the sample it should start on
    private long _next;
    private long _nextSample;
    private long _heldStart;
    private int _heldCount;
    private bool _ended;

    public FlacClipDecoder(Stream stream, FlacLayout layout)
    {
        _stream = stream;
        _layout = layout;
        _window = new FlacByteWindow(new ClipByteReader(stream), layout.AudioEnd, 1 << 17);
        _frame = new FlacFrameDecoder(layout.Info);
        _channels = layout.Channels;
        _block = layout.Info.MaxBlock >= 16 ? layout.Info.MaxBlock : 4096;
        _next = layout.FirstFrame;
        _nextSample = layout.FirstSample;
    }

    public override long Position => _position;

    public override void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, _layout.Frames);
        _position = frame;
        if (frame >= _layout.Frames)
            return;
        if (_heldCount > 0 && frame >= _heldStart && frame < _heldStart + _heldCount)
            return;
        if (!_ended && frame >= _nextSample && frame - _nextSample <= (long)ReadOnBlocks * _block)
            return;
        Locate(frame);
    }

    public override int Read(Span<float> interleaved)
    {
        int channels = _channels;
        int want = (int)Math.Min(interleaved.Length / channels, Math.Max(0, _layout.Frames - _position));
        int done = 0;
        while (done < want)
        {
            long heldEnd = _heldStart + _heldCount;
            if (_heldCount > 0 && _position >= _heldStart && _position < heldEnd)
            {
                int from = (int)(_position - _heldStart);
                int take = (int)Math.Min(want - done, heldEnd - _position);
                _frame.CopyTo(from, take, interleaved.Slice(done * channels, take * channels));
                done += take;
                _position += take;
            }
            else if (_heldCount > 0 && _position < _heldStart)
            {
                // what a damaged stretch held
                int take = (int)Math.Min(want - done, _heldStart - _position);
                interleaved.Slice(done * channels, take * channels).Clear();
                done += take;
                _position += take;
            }
            else if (!Next())
            {
                interleaved.Slice(done * channels, (want - done) * channels).Clear();
                _position += want - done;
                done = want;
            }
        }
        return done;
    }

    public override void Dispose() => _stream.Dispose();

    // the frame after the held one, or past a damaged stretch the next one that decodes
    private bool Next()
    {
        if (_ended)
            return false;
        long at = _next;
        if (FlacFrameSearch.DecodeAt(_window, _frame, at)
            || FlacFrameSearch.FindNext(_window, _frame, at + 1, _window.End, _layout.Variable, out at))
        {
            Hold(at);
            return true;
        }
        _ended = true;
        _heldCount = 0;
        return false;
    }

    private void Hold(long offset)
    {
        _heldStart = _layout.StartOf(_frame.Header);
        _heldCount = _frame.Header.BlockSize;
        _next = offset + _frame.FrameBytes;
        _nextSample = _heldStart + _heldCount;
    }

    // holds the frame with the target, or one a little before it to read on from
    private void Locate(long target)
    {
        _heldCount = 0;
        _ended = false;
        long lo = _layout.FirstFrame, loSample = _layout.FirstSample;
        long hi = _layout.AudioEnd, hiSample = _layout.Frames;
        if (target > loSample)
        {
            if (_layout.SeekPoint(target, out long point, out long pointSample, out long nextPoint, out long nextSample)
                && point > lo && FlacFrameSearch.DecodeAt(_window, _frame, point) && _layout.StartOf(_frame.Header) == pointSample)
            {
                if (target < pointSample + _frame.Header.BlockSize)
                {
                    Hold(point);
                    return;
                }
                lo = point + _frame.FrameBytes;
                loSample = pointSample + _frame.Header.BlockSize;
                if (nextPoint > lo && nextSample > target)
                {
                    hi = nextPoint;
                    hiSample = nextSample;
                }
            }
            for (int step = 0; step < MaxSteps && hi - lo > WalkBytes; step++)
            {
                // aimed a block early, so the frame found is more often the one holding the target than the one after
                double share = hiSample > loSample ? (double)(Math.Max(loSample, target - _block) - loSample) / (hiSample - loSample) : 0;
                long guess = Math.Clamp(lo + (long)(share * (hi - lo)), lo + 1, hi - 1);
                if (!FlacFrameSearch.FindNext(_window, _frame, guess, hi, _layout.Variable, out long at))
                {
                    hi = guess;
                    continue;
                }
                long start = _layout.StartOf(_frame.Header);
                int count = _frame.Header.BlockSize;
                if (start > target)
                {
                    hi = at;
                    hiSample = start;
                }
                else if (target < start + count)
                {
                    Hold(at);
                    return;
                }
                else
                {
                    lo = at + _frame.FrameBytes;
                    loSample = start + count;
                }
            }
        }
        _next = lo;
        _nextSample = loSample;
    }
}
