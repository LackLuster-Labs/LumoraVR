// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Casting;

// capture, conversion, encoding and parity run on the encode thread; a separate sender paces pieces to avoid keyframe bursts
// network callbacks only update reports; none of this runs on main or the world thread - xlinka
public sealed unsafe class ScreenCastSender : IRawFrameSink, IDisposable
{
    public delegate bool PieceSink(ushort sequence, ReadOnlySpan<byte> payload);

    // a viewer that hasn't reported for this long is gone or deaf, its loss stops counting
    private const double ViewerFreshSeconds = 2.0;
    // allow this many seconds for downloads still draining after the join completes - xlinka
    private const double JoinSettleSeconds = 5.0;
    // a joiner's ask in the settle goes out at once, again this often till a picture lands, one keyframe lost on a link
    // still clearing would cost it the whole settle
    private const double SettleAskSeconds = 1.5;
    private const double AskedKeyframeGap = 0.5;
    // a keyframe now and then whatever happens, viewers that need one sooner ask. every keyframe pulses the picture
    // soft for a moment and bursts the link, so it stays rare
    private const double KeyframeSeconds = 10.0;
    private const double StaticKeepAliveSeconds = 0.2;
    private const double ReopenGap = 2.0;
    private const double ReopenShift = 0.2;
    // apply cuts immediately or the congested queue keeps growing - xlinka
    private const double CutShift = 0.1;
    // a viewer's delay is judged against its own lowest of these windows, jitter on its path sits in every median
    private const double RiseEpochSeconds = 10.0;
    private const double PreviewSeconds = 1.0 / 30.0;
    private const double PaceSeconds = 0.006;
    private const double PaceTimes = 6.0;
    private const int MinPaceBits = 8_000_000;
    // loss counts over this many evaluations, half a second each. one window is a handful of pieces at a low rate and
    // a single loss in it read as several percent
    private const int LossWindows = 4;
    // the parity is sized for the loss seen with this much room, never for less than the floor
    private const double ParityMargin = 1.25;
    private const double ParityFloor = 0.005;

    private sealed class Viewer
    {
        public readonly int[] Received = new int[LossWindows];
        public readonly int[] Lost = new int[LossWindows];
        public int Rise;
        public int Reports;
        public int Dropped;
        public double Seen;
        public int RiseFloor = int.MaxValue;
        public int RiseFloorBefore = int.MaxValue;
        public double RiseEpoch = double.NegativeInfinity;
        public double QuietUntil = double.NegativeInfinity;
        // the last keyframe ask taken during the settle, and whether a picture has landed since it loaded in
        public double SettleAskAt = double.NegativeInfinity;
        public bool Pictured;
    }

    private readonly IScreenCastInput _input;
    private readonly ScreenCastPreset _preset;
    private readonly PieceSink _send;
    private readonly ScreenCastRate _rate;
    private readonly Thread _encodeThread;
    private readonly Thread _sendThread;
    private readonly ManualResetEventSlim _stopped = new(false);
    private readonly AutoResetEvent _queued = new(false);
    private readonly ConcurrentQueue<(byte[] Data, int Length)> _outgoing = new();
    private readonly object _viewersGate = new();
    private readonly Dictionary<ulong, Viewer> _viewers = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _queuedBytes;
    private volatile bool _stop;
    private volatile bool _keyframeAsked;
    private volatile bool _keyframeNow;
    private volatile int _bitrate;
    private int _window;
    private double _parityLoss = ParityFloor * ParityMargin;
    private LocaleText _problemText = LocaleText.Empty;

    public ScreenCastSender(IScreenCastInput input, ScreenCastQuality quality, PieceSink send)
    {
        _input = input;
        _preset = ScreenCastPreset.For(quality);
        _send = send;
        _rate = new ScreenCastRate(_preset.StartBitrate, _preset.MaxBitrate);
        _bitrate = _rate.Current;
        _encodeThread = new Thread(EncodeLoop) { IsBackground = true, Name = "Screen cast encode" };
        _sendThread = new Thread(SendLoop) { IsBackground = true, Name = "Screen cast send", Priority = ThreadPriority.AboveNormal };
        _encodeThread.Start();
        _sendThread.Start();
    }

    public ScreenCastPicture Preview { get; } = new();

    public volatile bool Paused;

    // what the encode thread settled on, read anywhere
    public string EncoderName { get; private set; } = string.Empty;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Bitrate => _bitrate;
    public int FramesSent { get; private set; }
    public int KeyframesSent { get; private set; }
    public int KeyframesAsked { get; private set; }
    public int FramesSkipped { get; private set; }
    public int RateCuts => _rate.Cuts;
    public int Viewers { get; private set; }
    public float WorstLoss { get; private set; }
    public int WorstRise { get; private set; }
    public long PiecesSent => Interlocked.Read(ref _piecesSent);
    private long _piecesSent;
    public long ParitySent => Interlocked.Read(ref _paritySent);
    private long _paritySent;

    public bool Failed { get; private set; }

    public LocaleText Problem
    {
        get
        {
            var input = _input.Problem;
            if (!input.IsEmpty)
                return input;
            lock (_viewersGate)
                return _problemText;
        }
    }

    // NETWORK DECODE THREAD. a viewer's report, never blocks
    public void OnRawFrame(ulong fromUser, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (!ScreenCastWire.TryReadReport(payload, out var report))
            return;
        bool counts;
        bool grant = false;
        lock (_viewersGate)
        {
            if (!_viewers.TryGetValue(fromUser, out var viewer))
            {
                if (_viewers.Count >= 256)
                    return;
                viewer = new Viewer();
                _viewers[fromUser] = viewer;
            }
            double now = Now;
            viewer.Seen = now;
            // a viewer still loading the world has its link full of it, its loss, delay and asks say nothing about
            // our rate and every keyframe it asked for would cost everyone. it counts again a settle after it is in
            if (report.Loading)
            {
                viewer.QuietUntil = now + JoinSettleSeconds;
                viewer.SettleAskAt = double.NegativeInfinity;
                viewer.Pictured = false;
            }
            else if (report.Shown > 0)
            {
                viewer.Pictured = true;
            }
            counts = now >= viewer.QuietUntil;
            if (counts)
            {
                viewer.Received[_window] += report.Received;
                viewer.Lost[_window] += report.Lost;
                viewer.Rise = System.Math.Max(viewer.Rise, report.Rise);
                viewer.Reports++;
                viewer.Dropped += report.Dropped;
            }
            // once its world is in an ask goes out at once so its first picture is a round trip away, and again every
            // SettleAskSeconds till one lands, a few keyframes a join at most. the rest waits for the settle to end
            else if (!report.Loading && report.WantsKeyframe && !viewer.Pictured && now - viewer.SettleAskAt >= SettleAskSeconds)
            {
                viewer.SettleAskAt = now;
                grant = true;
            }
        }
        if (counts && report.WantsKeyframe)
            _keyframeAsked = true;
        if (grant)
            _keyframeNow = true;
    }

    private double Now => _clock.Elapsed.TotalSeconds;

    // ENCODE THREAD

    private void EncodeLoop()
    {
        ScreenCastEncoder? encoder = null;
        var scaler = new ScreenCastScaler();
        var previewScaler = new ScreenCastScaler();
        byte[] rgba = Array.Empty<byte>();
        byte[] encoded = new byte[256 * 1024];
        uint frameNumber = 0;
        double interval = 1.0 / System.Math.Max(1, _preset.FrameRate);
        double next = Now;
        double lastEncode = double.NegativeInfinity;
        double lastKey = double.NegativeInfinity;
        double lastAskedKey = double.NegativeInfinity;
        double lastEvaluate = Now;
        double lastOpen = double.NegativeInfinity;
        double lastPreview = double.NegativeInfinity;
        int openWidth = 0, openHeight = 0;
        try
        {
            while (!_stop)
            {
                double now = Now;
                if (now < next)
                {
                    int wait = (int)((next - now) * 1000.0);
                    if (wait > 0)
                        _stopped.Wait(wait);
                    else
                        Thread.Yield();
                    continue;
                }
                next = now - next > interval * 4 ? now + interval : next + interval;

                if (now - lastEvaluate >= ScreenCastRate.EvaluateSeconds)
                {
                    lastEvaluate = now;
                    Evaluate(now);
                }
                if (Paused)
                    continue;

                // the pace queue is behind, a grab now only waits in it. skipping the grab keeps the chain whole,
                // dropping an encoded frame would break every viewer's decoder
                long backlog = Interlocked.Read(ref _queuedBytes);
                if (backlog * 8.0 > PaceBits * interval * 1.5)
                {
                    FramesSkipped++;
                    continue;
                }

                if (!_input.TryGrab(ref rgba, out int width, out int height, out bool changed))
                    continue;
                if (!changed && now - lastEncode < StaticKeepAliveSeconds && encoder != null)
                    continue;

                _preset.Fit(width, height, out int outWidth, out int outHeight);
                bool reopen = encoder == null || outWidth != openWidth || outHeight != openHeight;
                // every rate change costs a keyframe, live or reopened, so small steps up wait and pile up. a cut goes
                // at once, the link is queueing
                if (!reopen && encoder != null)
                {
                    bool cut = _bitrate <= encoder.Bitrate * (1.0 - CutShift);
                    bool due = now - lastOpen >= ReopenGap && _bitrate >= encoder.Bitrate * (1.0 + ReopenShift);
                    if (cut || due)
                    {
                        if (encoder.LiveBitrate)
                        {
                            encoder.SetBitrate(_bitrate);
                            lastOpen = now;
                        }
                        else
                        {
                            reopen = true;
                        }
                    }
                }
                if (reopen)
                {
                    encoder?.Dispose();
                    encoder = OpenEncoder(outWidth, outHeight);
                    lastOpen = now;
                    if (encoder == null)
                    {
                        Failed = true;
                        return;
                    }
                    openWidth = outWidth;
                    openHeight = outHeight;
                    Width = outWidth;
                    Height = outHeight;
                }

                if (!encoder!.MakeWritable())
                    continue;
                bool converted;
                fixed (byte* pixels = rgba)
                    converted = scaler.ToFrame(pixels, width, height, encoder.Frame);
                if (!converted)
                    continue;

                bool key = false;
                if ((_keyframeAsked && now - lastAskedKey >= AskedKeyframeGap) || _keyframeNow)
                {
                    _keyframeAsked = false;
                    _keyframeNow = false;
                    lastAskedKey = now;
                    key = true;
                    KeyframesAsked++;
                }
                if (now - lastKey >= KeyframeSeconds)
                    key = true;

                uint grabbed = ScreenCastWire.NowMs();
                int length = encoder.Encode(key, ref encoded, out bool isKey);
                if (length < 0)
                {
                    LumoraLogger.Warn($"ScreenCast: {encoder.Name} refused a frame, reopening");
                    encoder.Dispose();
                    encoder = null;
                    continue;
                }
                lastEncode = now;
                if (length == 0)
                    continue;
                if (isKey)
                {
                    lastKey = now;
                    KeyframesSent++;
                }
                Queue(frameNumber++, encoded, length, isKey, encoder.Refreshes, grabbed);
                FramesSent++;

                if (now - lastPreview >= PreviewSeconds)
                {
                    lastPreview = now;
                    PublishPreview(previewScaler, rgba, width, height, outWidth, outHeight);
                }
            }
        }
        catch (Exception ex)
        {
            Failed = true;
            SetProblem("ScreenCast.Problem.Broke".AsLocale("Screen sharing stopped working."), ex.Message);
            LumoraLogger.Error($"ScreenCast: the encode thread threw: {ex}");
        }
        finally
        {
            encoder?.Dispose();
            scaler.Dispose();
            previewScaler.Dispose();
            _input.Dispose();
            LumoraLogger.Log($"ScreenCast: share ended, {FramesSent} frames, {KeyframesSent} keyframes ({KeyframesAsked} asked by viewers), {FramesSkipped} grabs skipped, {RateCuts} rate cuts, {ParitySent} parity of {PiecesSent + ParitySent} pieces, last worst loss {WorstLoss * 100f:0.0}% and queue rise {WorstRise} ms");
        }
    }

    private ScreenCastEncoder? OpenEncoder(int width, int height)
    {
        if (!ScreenCastCodecs.EnsureLoaded())
        {
            SetProblem(ScreenCastCodecs.Problem, "no libraries");
            return null;
        }
        var tried = new List<string>();
        string? working = ScreenCastCodecs.Working;
        if (working != null)
            tried.Add(working);
        foreach (var name in ScreenCastCodecs.EncoderOrder)
        {
            if (!tried.Contains(name))
                tried.Add(name);
        }
        var problems = new List<string>();
        foreach (var name in tried)
        {
            var encoder = ScreenCastEncoder.Open(name, width, height, _preset.FrameRate, _bitrate, out string problem);
            if (encoder != null)
            {
                ScreenCastCodecs.Working = name;
                EncoderName = name;
                LumoraLogger.Log($"ScreenCast: encoding {width}x{height} at {_preset.FrameRate} fps, {_bitrate / 1000} kbit/s with {name}");
                return encoder;
            }
            problems.Add($"{name}: {problem}");
        }
        SetProblem("ScreenCast.Problem.NoEncoder".AsLocale("No video encoder would start on this machine."), string.Join(", ", problems));
        return null;
    }

    private void SetProblem(LocaleText text, string detail)
    {
        lock (_viewersGate)
            _problemText = text;
        LumoraLogger.Warn($"ScreenCast: {text.Resolve()} {detail}");
    }

    // the worst fresh viewer's loss, queue and broken frames, and our own queue, decide the next rate and the parity
    private void Evaluate(double now)
    {
        double worst = 0, newest = 0, recent = 0;
        int rise = 0;
        int dropped = 0;
        int fresh = 0;
        lock (_viewersGate)
        {
            List<ulong>? gone = null;
            int next = (_window + 1) % LossWindows;
            foreach (var (user, viewer) in _viewers)
            {
                if (now - viewer.Seen > ViewerFreshSeconds * 5)
                {
                    (gone ??= new List<ulong>()).Add(user);
                    continue;
                }
                if (now - viewer.Seen <= ViewerFreshSeconds)
                {
                    fresh++;
                    int received = 0, lost = 0;
                    for (int i = 0; i < LossWindows; i++)
                    {
                        received += viewer.Received[i];
                        lost += viewer.Lost[i];
                    }
                    double windowed = received + lost >= 30 ? (double)lost / (received + lost) : 0;
                    worst = System.Math.Max(worst, windowed);
                    // a loss that only just started sizes the parity at once, and the rate judges the newest half
                    // second so a cut isnt judged again on the loss that caused it
                    int r = viewer.Received[_window], l = viewer.Lost[_window];
                    if (r + l >= 100)
                        newest = System.Math.Max(newest, (double)l / (r + l));
                    recent = System.Math.Max(recent, r + l >= 60 ? (double)l / (r + l) : windowed);
                    if (viewer.Reports > 0)
                    {
                        if (now - viewer.RiseEpoch >= RiseEpochSeconds)
                        {
                            viewer.RiseFloorBefore = viewer.RiseFloor;
                            viewer.RiseFloor = int.MaxValue;
                            viewer.RiseEpoch = now;
                        }
                        viewer.RiseFloor = System.Math.Min(viewer.RiseFloor, viewer.Rise);
                        rise = System.Math.Max(rise, viewer.Rise - System.Math.Min(viewer.RiseFloor, viewer.RiseFloorBefore));
                    }
                    dropped = System.Math.Max(dropped, viewer.Dropped);
                }
                viewer.Rise = 0;
                viewer.Reports = 0;
                viewer.Dropped = 0;
                viewer.Received[next] = 0;
                viewer.Lost[next] = 0;
            }
            _window = next;
            if (gone != null)
            {
                foreach (var user in gone)
                    _viewers.Remove(user);
            }
        }
        Viewers = fresh;
        WorstLoss = (float)worst;
        _parityLoss = System.Math.Clamp(System.Math.Max(worst, newest) * ParityMargin, ParityFloor * ParityMargin, 0.3);
        // measure this queue at the pacing rate, not encoder bitrate, or keyframes cause repeated bitrate cuts.
        // reliable backlog is unrelated; these pieces never queue behind it - xlinka
        double pacedMs = Interlocked.Read(ref _queuedBytes) * 8.0 * 1000.0 / PaceBits;
        double queueMs = System.Math.Max(rise, pacedMs);
        WorstRise = rise;
        _bitrate = _rate.Evaluate(now, recent, queueMs, dropped);
    }

    private void Queue(uint frame, byte[] data, int length, bool key, bool refresh, uint grabbed)
    {
        int count = (length + ScreenCastWire.PieceBytes - 1) / ScreenCastWire.PieceBytes;
        if (count > ScreenCastWire.MaxPieces)
        {
            LumoraLogger.Warn($"ScreenCast: a {length} byte frame is over the piece cap, dropped and a keyframe asked");
            _keyframeAsked = true;
            return;
        }
        byte flags = (byte)((key ? ScreenCastWire.FlagKeyframe : 0) | (refresh ? ScreenCastWire.FlagRefresh : 0));
        for (int i = 0; i < count; i++)
        {
            int offset = i * ScreenCastWire.PieceBytes;
            int size = System.Math.Min(ScreenCastWire.PieceBytes, length - offset);
            var piece = ArrayPool<byte>.Shared.Rent(ScreenCastWire.MediaHeader + size);
            ScreenCastWire.WritePiece(piece, new ScreenCastWire.Piece(frame, i, count, flags, grabbed));
            Buffer.BlockCopy(data, offset, piece, ScreenCastWire.MediaHeader, size);
            _outgoing.Enqueue((piece, ScreenCastWire.MediaHeader + size));
            Interlocked.Add(ref _queuedBytes, ScreenCastWire.MediaHeader + size);
        }
        QueueParity(frame, data.AsSpan(0, length), count, flags, grabbed);
        _queued.Set();
    }

    // right behind the frame's own pieces, a row of every block before the next row so a burst at the end of the
    // frame takes one row from each block and not a whole block's worth
    private void QueueParity(uint frame, ReadOnlySpan<byte> data, int count, byte flags, uint grabbed)
    {
        int blocks = ScreenCastParity.Blocks(count);
        Span<int> rows = stackalloc int[ScreenCastParity.MaxBlocks];
        int most = 0;
        double loss = _parityLoss;
        for (int b = 0; b < blocks; b++)
        {
            rows[b] = ScreenCastParity.Rows(ScreenCastParity.BlockSize(count, blocks, b), loss);
            most = System.Math.Max(most, rows[b]);
        }
        for (int row = 0; row < most; row++)
        {
            for (int b = 0; b < blocks; b++)
            {
                if (row >= rows[b])
                    continue;
                var piece = ArrayPool<byte>.Shared.Rent(ScreenCastWire.MaxParityPayload);
                ScreenCastWire.WriteParity(piece, new ScreenCastWire.ParityPiece(frame, count, flags, grabbed, data.Length, blocks, b, row, rows[b]));
                ScreenCastParity.Encode(data, count, blocks, b, row, ScreenCastWire.PieceBytes,
                    piece.AsSpan(ScreenCastWire.ParityHeader, ScreenCastWire.PieceBytes));
                _outgoing.Enqueue((piece, ScreenCastWire.MaxParityPayload));
                Interlocked.Add(ref _queuedBytes, ScreenCastWire.MaxParityPayload);
            }
        }
    }

    // the sharer sees what goes out at the size it goes out, not the raw monitor, uploading a 1440p frame on main
    // every frame costs more than the whole share
    private void PublishPreview(ScreenCastScaler scaler, byte[] rgba, int width, int height, int outWidth, int outHeight)
    {
        var target = Preview.Borrow(outWidth, outHeight);
        if (outWidth == width && outHeight == height)
        {
            Buffer.BlockCopy(rgba, 0, target, 0, outWidth * outHeight * 4);
        }
        else
        {
            bool done;
            fixed (byte* from = rgba)
            fixed (byte* to = target)
                done = scaler.Resize(from, width, height, to, outWidth, outHeight);
            if (!done)
                return;
        }
        Preview.Publish(target, outWidth, outHeight);
    }

    // SEND THREAD

    // an ordinary frame fits the burst and goes at once, a keyframe spreads over a few ms past it
    private double PaceBits => System.Math.Max(MinPaceBits, _bitrate * PaceTimes);

    private void SendLoop()
    {
        // parity counts on its own so a viewer without the repair sees no gaps in the media pieces
        ushort sequence = 0;
        ushort paritySequence = 0;
        double tokens = 0;
        double last = Now;
        try
        {
            while (!_stop)
            {
                if (_outgoing.IsEmpty)
                {
                    _queued.WaitOne(50);
                    continue;
                }
                double now = Now;
                double bytesPerSecond = PaceBits / 8.0;
                tokens = System.Math.Min(tokens + bytesPerSecond * (now - last), System.Math.Max(ScreenCastWire.MaxParityPayload * 2, bytesPerSecond * PaceSeconds));
                last = now;
                while (tokens > 0 && _outgoing.TryDequeue(out var piece))
                {
                    Interlocked.Add(ref _queuedBytes, -piece.Length);
                    tokens -= piece.Length;
                    bool parity = piece.Data[0] == ScreenCastWire.Parity;
                    try
                    {
                        if (_send(parity ? paritySequence : sequence, piece.Data.AsSpan(0, piece.Length)))
                        {
                            if (parity)
                                Interlocked.Increment(ref _paritySent);
                            else
                                Interlocked.Increment(ref _piecesSent);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(piece.Data);
                    }
                    if (parity)
                        paritySequence++;
                    else
                        sequence++;
                }
                if (!_outgoing.IsEmpty)
                    Thread.Sleep(1);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"ScreenCast: the send thread threw: {ex}");
        }
        finally
        {
            while (_outgoing.TryDequeue(out var left))
                ArrayPool<byte>.Shared.Return(left.Data);
        }
    }

    // never blocks, the threads see the flag and free the codec themselves
    public void Dispose()
    {
        _stop = true;
        _stopped.Set();
        _queued.Set();
    }
}
