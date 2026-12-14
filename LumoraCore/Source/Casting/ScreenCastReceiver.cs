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

// copy packets off the network thread and assemble, recover parity and decode on a dedicated worker
// drop an unrecoverable frame when a newer frame arrives. on a sweeping stream the next frames decode on and the sweep
// mends the picture, otherwise hold the picture and request keyframes until one decodes - xlinka
public sealed class ScreenCastReceiver : IRawFrameSink, IDisposable
{
    public delegate bool ReportSink(ReadOnlySpan<byte> payload);

    private const int Slots = 4;
    private const double ReportSeconds = 0.25;
    // a keyframe crossing a thin link behind other viewers takes longer than this to land, so each ask waits twice as
    // long as the last till one decodes
    private const double AskGapSeconds = 0.3;
    private const double MostAskGapSeconds = 2.0;
    // a frame nothing has arrived for in this long is done arriving. counted from its newest piece, a keyframe
    // crossing a thin upload behind several viewers takes far longer than a frame interval to land and is fine
    private const double QuietSeconds = 0.12;
    // the picture counts as live while a new one landed this recently, a repair or a keyframe round trip holds the
    // last good picture without a waiting sign
    private const double LiveHoldSeconds = 1.0;

    private readonly struct Arrival
    {
        public readonly ScreenCastWire.Piece Piece;
        public readonly byte[] Data;
        public readonly int Length;
        // parity only, Row < 0 for a media piece
        public readonly int FrameLength;
        public readonly int Block;
        public readonly int Row;
        public readonly int Rows;

        public Arrival(in ScreenCastWire.Piece piece, byte[] data, int length)
        {
            Piece = piece;
            Data = data;
            Length = length;
            FrameLength = 0;
            Block = 0;
            Row = -1;
            Rows = 0;
        }

        public Arrival(in ScreenCastWire.ParityPiece parity, byte[] data, int length)
        {
            Piece = new ScreenCastWire.Piece(parity.Frame, 0, parity.Count, parity.Flags, parity.SenderMs);
            Data = data;
            Length = length;
            FrameLength = parity.Length;
            Block = parity.Block;
            Row = parity.Row;
            Rows = parity.Rows;
        }

        public bool IsParity => Row >= 0;
    }

    private sealed class Frame
    {
        public bool Used;
        public uint Number;
        public int Count;
        public int Have;
        public int Length;
        public byte Flags;
        public uint SenderMs;
        public double Last;
        public bool[] Got = new bool[ScreenCastWire.MaxPieces];
        public byte[] Data = new byte[64 * 1024];
        // parity that came for this frame, in arrival order
        public int FullLength;
        public int ParityCount;
        public int[] ParityBlock = new int[64];
        public int[] ParityRow = new int[64];
        public byte[] ParityData = new byte[64 * ScreenCastWire.PieceBytes];

        public void Reset(in ScreenCastWire.Piece piece, double now)
        {
            Used = true;
            Number = piece.Frame;
            Count = piece.Count;
            Have = 0;
            Length = 0;
            FullLength = 0;
            ParityCount = 0;
            Flags = piece.Flags;
            SenderMs = piece.SenderMs;
            Last = now;
            Array.Clear(Got, 0, Count);
        }
    }

    private readonly ReportSink _report;
    private readonly ConcurrentQueue<Arrival> _arrivals = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Frame[] _frames = new Frame[Slots];
    private readonly byte[] _scratch = new byte[ScreenCastParity.MaxRows * ScreenCastWire.PieceBytes];
    private volatile bool _stop;
    private volatile int _frameRate = 30;

    // median first-piece delay minus the recent minimum removes clock offset without counting frame size as queueing - xlinka
    private const double DelayWindowSeconds = 10.0;
    private int _quickest = int.MaxValue;
    private int _quickestBefore = int.MaxValue;
    private double _windowStart;
    private readonly List<int> _delays = new();

    // network decode thread only
    private bool _haveSequence;
    private ushort _expected;
    private bool _haveParitySequence;
    private ushort _expectedParity;
    private int _received;
    private int _lost;
    private int _queuedPieces;

    // a keyframe has decoded since the start, the decoder has its parameters and a picture to build on
    private bool _keyed;

    public ScreenCastReceiver(ReportSink report)
    {
        _report = report;
        for (int i = 0; i < Slots; i++)
            _frames[i] = new Frame();
        _thread = new Thread(Run) { IsBackground = true, Name = "Screen cast decode" };
        _thread.Start();
    }

    public ScreenCastPicture Picture { get; } = new();

    // sender frame rate used for the drop deadline - xlinka
    public int FrameRate
    {
        get => _frameRate;
        set => _frameRate = System.Math.Clamp(value, 1, 240);
    }

    // in sync with the sharer, false from the start till a keyframe decodes and after any break
    public bool Synced { get; private set; }

    // world thread writes this and every receiver report includes it - xlinka
    public volatile bool Loading;

    // what the panel shows as live, a picture that is still moving. a break the parity or a keyframe mends within
    // LiveHoldSeconds keeps the last good picture up and stays live
    public bool Live => Picture.HasPicture && Now - Volatile.Read(ref _lastShownAt) < LiveHoldSeconds;

    private double _lastShownAt = double.NegativeInfinity;

    public int FramesShown { get; private set; }
    public int FramesDropped { get; private set; }
    public int FramesRepaired { get; private set; }
    // gaps the sweep mended without a keyframe
    public int GapsHealed { get; private set; }
    public int KeyframesAsked { get; private set; }
    public long PiecesLost => Interlocked.Read(ref _totalLost);
    public long PiecesReceived => Interlocked.Read(ref _totalReceived);
    public long PiecesRecovered => Interlocked.Read(ref _totalRecovered);
    private long _totalLost;
    private long _totalReceived;
    private long _totalRecovered;

    // newest frame number shown, goes back in every report
    public uint LastShownFrame { get; private set; }

    public LocaleText Problem { get; private set; } = LocaleText.Empty;

    // NETWORK DECODE THREAD. a copy and a queue, nothing else
    public void OnRawFrame(ulong fromUser, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (_stop || payload.Length == 0)
            return;
        Arrival arrival;
        ReadOnlySpan<byte> data;
        if (payload[0] == ScreenCastWire.Parity)
        {
            if (!ScreenCastWire.TryReadParity(payload, out var parity, out data))
                return;
            Count(sequence, ref _haveParitySequence, ref _expectedParity);
            if (!Admit())
                return;
            var copy = ArrayPool<byte>.Shared.Rent(data.Length);
            data.CopyTo(copy);
            arrival = new Arrival(parity, copy, data.Length);
        }
        else
        {
            if (!ScreenCastWire.TryReadPiece(payload, out var piece, out data))
                return;
            Count(sequence, ref _haveSequence, ref _expected);
            if (!Admit())
                return;
            var copy = ArrayPool<byte>.Shared.Rent(data.Length);
            data.CopyTo(copy);
            arrival = new Arrival(piece, copy, data.Length);
        }
        _arrivals.Enqueue(arrival);
        _wake.Set();
    }

    private void Count(ushort sequence, ref bool have, ref ushort expected)
    {
        if (have)
        {
            ushort gap = (ushort)(sequence - expected);
            if (gap < 0x8000)
            {
                Interlocked.Add(ref _lost, gap);
                Interlocked.Add(ref _totalLost, gap);
                expected = (ushort)(sequence + 1);
            }
        }
        else
        {
            have = true;
            expected = (ushort)(sequence + 1);
        }
        Interlocked.Increment(ref _received);
        Interlocked.Increment(ref _totalReceived);
    }

    // a decoder that cant keep up drops at the door, a queue of stale pieces is only latency
    private bool Admit()
    {
        if (Interlocked.Increment(ref _queuedPieces) <= ScreenCastWire.MaxPieces * 2)
            return true;
        Interlocked.Decrement(ref _queuedPieces);
        return false;
    }

    // counts since the last report, taken on the worker, added on the network thread
    private (int Received, int Lost) TakeCounts()
    {
        int received = Interlocked.Exchange(ref _received, 0);
        int lost = Interlocked.Exchange(ref _lost, 0);
        return (received, lost);
    }

    private double Now => _clock.Elapsed.TotalSeconds;

    // DECODE WORKER

    private void Run()
    {
        ScreenCastDecoder? decoder = null;
        bool haveDone = false;
        uint done = 0;
        double lastReport = Now;
        double lastAsk = double.NegativeInfinity;
        double askGap = AskGapSeconds;
        int shownSinceReport = 0, droppedSinceReport = 0;
        bool wasLoading = false;
        try
        {
            if (!ScreenCastCodecs.EnsureLoaded())
            {
                Problem = ScreenCastCodecs.Problem;
                DrainAll();
                return;
            }
            decoder = ScreenCastDecoder.Open(out string problem);
            if (decoder == null)
            {
                Problem = "ScreenCast.Problem.NoDecoder".AsLocale("This machine cannot decode shared screens.");
                LumoraLogger.Warn($"ScreenCast: no decoder, {problem}");
                DrainAll();
                return;
            }

            while (!_stop)
            {
                _wake.WaitOne(10);
                double now = Now;
                while (_arrivals.TryDequeue(out var arrival))
                {
                    Interlocked.Decrement(ref _queuedPieces);
                    try
                    {
                        Place(arrival, now, ref haveDone, ref done, decoder, ref shownSinceReport, ref droppedSinceReport);
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(arrival.Data);
                    }
                }
                Expire(now, ref haveDone, ref done, decoder, ref shownSinceReport, ref droppedSinceReport);

                // the world just came in, say so and ask for a keyframe in the same report. the host held the picture
                // back while it loaded so there is nothing to wait for
                bool loading = Loading;
                bool loaded = wasLoading && !loading;
                wasLoading = loading;
                if (Synced)
                    askGap = AskGapSeconds;
                bool ask = !Synced && !loading && (loaded || (now - lastAsk >= askGap && Interlocked.Read(ref _totalReceived) > 0));
                if (ask || now - lastReport >= ReportSeconds)
                {
                    if (ask)
                    {
                        if (!loaded && now - lastAsk < askGap * 2)
                            askGap = System.Math.Min(MostAskGapSeconds, askGap * 2);
                        lastAsk = now;
                        KeyframesAsked++;
                    }
                    lastReport = now;
                    var (received, lost) = TakeCounts();
                    SendReport(ask, loading, received, lost, shownSinceReport, droppedSinceReport, TakeRise());
                    shownSinceReport = 0;
                    droppedSinceReport = 0;
                }
            }
        }
        catch (Exception ex)
        {
            Problem = "ScreenCast.Problem.Broke".AsLocale("Screen sharing stopped working.");
            LumoraLogger.Error($"ScreenCast: the decode thread threw: {ex}");
        }
        finally
        {
            decoder?.Dispose();
            DrainAll();
            if (PiecesReceived > 0)
                LumoraLogger.Log($"ScreenCast: watched {FramesShown} frames, {FramesDropped} dropped, {FramesRepaired} repaired ({PiecesRecovered} pieces rebuilt), {GapsHealed} gaps mended by the sweep, {KeyframesAsked} keyframe asks, {PiecesLost} of {PiecesReceived + PiecesLost} pieces lost");
        }
    }

    private void DrainAll()
    {
        while (_arrivals.TryDequeue(out var left))
        {
            Interlocked.Decrement(ref _queuedPieces);
            ArrayPool<byte>.Shared.Return(left.Data);
        }
    }

    private void SendReport(bool ask, bool loading, int received, int lost, int shown, int dropped, int rise)
    {
        Span<byte> payload = stackalloc byte[ScreenCastWire.FeedbackBytes];
        byte flags = (byte)((ask ? ScreenCastWire.AskKeyframe : 0) | (loading ? ScreenCastWire.ViewerLoading : 0));
        ScreenCastWire.WriteReport(payload, new ScreenCastWire.Report(flags,
            received, lost, shown, dropped, LastShownFrame, rise));
        try
        {
            _report(payload);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ScreenCast: a report would not send: {ex.Message}");
        }
    }

    // frame a is after frame b on a wrapping counter
    private static bool After(uint a, uint b) => (int)(a - b) > 0;

    private void Place(in Arrival arrival, double now, ref bool haveDone, ref uint done, ScreenCastDecoder decoder,
        ref int shown, ref int dropped)
    {
        var piece = arrival.Piece;
        if (haveDone && !After(piece.Frame, done))
            return;

        // a piece two frames on means anything older still open is past saving, its parity went out before that
        for (int i = 0; i < Slots; i++)
        {
            var open = _frames[i];
            if (open.Used && After(piece.Frame, open.Number + 1))
                Drop(open, ref haveDone, ref done, ref dropped);
        }

        Frame? slot = null;
        for (int i = 0; i < Slots && slot == null; i++)
        {
            if (_frames[i].Used && _frames[i].Number == piece.Frame)
                slot = _frames[i];
        }
        if (slot == null)
        {
            for (int i = 0; i < Slots && slot == null; i++)
            {
                if (!_frames[i].Used)
                    slot = _frames[i];
            }
            if (slot == null)
            {
                slot = Oldest();
                Drop(slot, ref haveDone, ref done, ref dropped);
            }
            slot.Reset(piece, now);
            NoteDelay((int)(ScreenCastWire.NowMs() - piece.SenderMs));
        }
        if (piece.Count != slot.Count)
            return;
        slot.Last = now;

        if (arrival.IsParity)
        {
            AddParity(slot, arrival);
        }
        else
        {
            if (slot.Got[piece.Index])
                return;
            // every piece but the last is full size, anything else is a bent sender
            if (piece.Index < piece.Count - 1 && arrival.Length != ScreenCastWire.PieceBytes)
                return;
            int offset = piece.Index * ScreenCastWire.PieceBytes;
            int end = offset + arrival.Length;
            Fit(slot, slot.Count * ScreenCastWire.PieceBytes);
            Buffer.BlockCopy(arrival.Data, 0, slot.Data, offset, arrival.Length);
            slot.Got[piece.Index] = true;
            slot.Have++;
            if (piece.Index == piece.Count - 1)
            {
                slot.Length = end;
                // the parity counts the short last piece as zero padded
                Array.Clear(slot.Data, end, offset + ScreenCastWire.PieceBytes - end);
            }
        }

        if (slot.Have == slot.Count)
            Complete(slot, ref haveDone, ref done, decoder, ref shown, ref dropped);
        else if (slot.ParityCount > 0 && slot.Have + slot.ParityCount >= slot.Count && Repair(slot))
            Complete(slot, ref haveDone, ref done, decoder, ref shown, ref dropped);
    }

    private static void Fit(Frame slot, int bytes)
    {
        if (slot.Data.Length < bytes)
            Array.Resize(ref slot.Data, System.Math.Max(bytes, slot.Data.Length * 2));
    }

    private static void AddParity(Frame slot, in Arrival arrival)
    {
        for (int i = 0; i < slot.ParityCount; i++)
        {
            if (slot.ParityBlock[i] == arrival.Block && slot.ParityRow[i] == arrival.Row)
                return;
        }
        if (slot.ParityCount >= ScreenCastWire.MaxPieces)
            return;
        int at = slot.ParityCount;
        if (slot.ParityBlock.Length <= at)
        {
            Array.Resize(ref slot.ParityBlock, slot.ParityBlock.Length * 2);
            Array.Resize(ref slot.ParityRow, slot.ParityRow.Length * 2);
        }
        int need = (at + 1) * ScreenCastWire.PieceBytes;
        if (slot.ParityData.Length < need)
            Array.Resize(ref slot.ParityData, System.Math.Max(need, slot.ParityData.Length * 2));
        Buffer.BlockCopy(arrival.Data, 0, slot.ParityData, at * ScreenCastWire.PieceBytes, ScreenCastWire.PieceBytes);
        slot.ParityBlock[at] = arrival.Block;
        slot.ParityRow[at] = arrival.Row;
        slot.ParityCount++;
        slot.FullLength = arrival.FrameLength;
    }

    // every block with fewer pieces missing than parity rows that came gets rebuilt, true once the frame is whole
    private bool Repair(Frame slot)
    {
        int count = slot.Count;
        int blocks = ScreenCastParity.Blocks(count);
        if (blocks > ScreenCastParity.MaxBlocks)
            return false;
        Span<int> missing = stackalloc int[ScreenCastParity.MaxBlocks];
        Span<int> parity = stackalloc int[ScreenCastParity.MaxBlocks];
        for (int i = 0; i < count; i++)
        {
            if (!slot.Got[i])
                missing[i % blocks]++;
        }
        for (int i = 0; i < slot.ParityCount; i++)
        {
            if (slot.ParityBlock[i] < blocks)
                parity[slot.ParityBlock[i]]++;
        }
        for (int b = 0; b < blocks; b++)
        {
            if (missing[b] > parity[b] || missing[b] > ScreenCastParity.MaxRows)
                return false;
        }
        if (slot.FullLength <= (count - 1) * ScreenCastWire.PieceBytes || slot.FullLength > count * ScreenCastWire.PieceBytes)
            return false;

        Fit(slot, count * ScreenCastWire.PieceBytes);
        Span<int> rows = stackalloc int[ScreenCastParity.MaxRows];
        Span<int> offsets = stackalloc int[ScreenCastParity.MaxRows];
        int rebuilt = 0;
        for (int b = 0; b < blocks; b++)
        {
            int e = missing[b];
            if (e == 0)
                continue;
            int taken = 0;
            for (int i = 0; i < slot.ParityCount && taken < e; i++)
            {
                if (slot.ParityBlock[i] != b)
                    continue;
                rows[taken] = slot.ParityRow[i];
                offsets[taken] = i * ScreenCastWire.PieceBytes;
                taken++;
            }
            if (!ScreenCastParity.Rebuild(slot.Data.AsSpan(0, count * ScreenCastWire.PieceBytes), count, blocks, b,
                ScreenCastWire.PieceBytes, slot.Got, rows.Slice(0, e), offsets.Slice(0, e), slot.ParityData, _scratch))
                return false;
            rebuilt += e;
        }
        for (int i = 0; i < count; i++)
            slot.Got[i] = true;
        slot.Have = count;
        slot.Length = slot.FullLength;
        FramesRepaired++;
        Interlocked.Add(ref _totalRecovered, rebuilt);
        return true;
    }

    private Frame Oldest()
    {
        Frame oldest = _frames[0];
        for (int i = 1; i < Slots; i++)
        {
            if (After(oldest.Number, _frames[i].Number))
                oldest = _frames[i];
        }
        return oldest;
    }

    private void Complete(Frame slot, ref bool haveDone, ref uint done, ScreenCastDecoder decoder, ref int shown, ref int dropped)
    {
        uint number = slot.Number;
        bool key = (slot.Flags & ScreenCastWire.FlagKeyframe) != 0;
        // anything older still open never finished
        for (int i = 0; i < Slots; i++)
        {
            var open = _frames[i];
            if (open.Used && open != slot && After(number, open.Number))
                Drop(open, ref haveDone, ref done, ref dropped);
        }
        bool gap = haveDone && number != done + 1;
        // a sweeping stream decodes straight on over a gap once a keyframe has started it, the decoder fills the
        // missing frame with the last one and the sweep paints over whatever that got wrong within a second
        bool heals = (slot.Flags & ScreenCastWire.FlagRefresh) != 0 && _keyed;
        if (gap && !key && Synced && heals)
            GapsHealed++;
        else if (gap && !key)
            Synced = false;
        haveDone = true;
        done = number;
        slot.Used = false;

        if (!Synced && !key)
        {
            FramesDropped++;
            dropped++;
            return;
        }
        int result = decoder.Decode(slot.Data, slot.Length, Picture);
        if (result < 0)
        {
            Synced = false;
            FramesDropped++;
            dropped++;
            return;
        }
        if (key)
        {
            Synced = true;
            _keyed = true;
        }
        if (result > 0)
        {
            FramesShown++;
            shown++;
            LastShownFrame = number;
            Volatile.Write(ref _lastShownAt, Now);
        }
    }

    private void NoteDelay(int delay)
    {
        double now = Now;
        if (now - _windowStart > DelayWindowSeconds)
        {
            _windowStart = now;
            _quickestBefore = _quickest;
            _quickest = int.MaxValue;
        }
        _quickest = System.Math.Min(_quickest, delay);
        if (_delays.Count < 512)
            _delays.Add(delay);
    }

    // the window's median first piece delay over the quickest lately
    private int TakeRise()
    {
        int floor = System.Math.Min(_quickest, _quickestBefore);
        if (_delays.Count == 0 || floor == int.MaxValue)
        {
            _delays.Clear();
            return 0;
        }
        _delays.Sort();
        int median = _delays[_delays.Count / 2];
        _delays.Clear();
        return System.Math.Max(0, median - floor);
    }

    private void Drop(Frame slot, ref bool haveDone, ref uint done, ref int dropped)
    {
        if (!slot.Used)
            return;
        slot.Used = false;
        // the next frame to complete sees the gap and decides, the sweep may mend it
        if ((slot.Flags & ScreenCastWire.FlagRefresh) == 0 || !_keyed)
            Synced = false;
        FramesDropped++;
        dropped++;
        if (!haveDone || After(slot.Number, done))
        {
            haveDone = true;
            done = slot.Number;
        }
    }

    // a frame nothing arrived for in a while has had all it will get, the parity gets a last look first
    private void Expire(double now, ref bool haveDone, ref uint done, ScreenCastDecoder decoder, ref int shown, ref int dropped)
    {
        double limit = System.Math.Max(QuietSeconds, 3.0 / _frameRate);
        for (int i = 0; i < Slots; i++)
        {
            var open = _frames[i];
            if (!open.Used || now - open.Last <= limit)
                continue;
            if (open.ParityCount > 0 && open.Have + open.ParityCount >= open.Count && Repair(open))
                Complete(open, ref haveDone, ref done, decoder, ref shown, ref dropped);
            else
                Drop(open, ref haveDone, ref done, ref dropped);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
    }
}
