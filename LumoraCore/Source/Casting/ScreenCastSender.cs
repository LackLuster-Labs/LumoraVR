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

// capture, conversion, encoding and parity run on the encode thread. a separate sender paces pieces, a keyframe at
// about twice the rate so the host's copy to each viewer never takes it as one burst
// network callbacks only update reports, none of this runs on main or the world thread - xlinka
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
    // asks that come in while a keyframe is still going out, or this soon after its last piece left, were sent before
    // it got there and it answers them. one keyframe for every viewer that lost the picture at once
    private const double KeyCoverSeconds = 0.5;
    // a viewer whose asked keyframe did not get it a picture asks into a link too thin for one, each of its asks then
    // waits twice as long as the last, so one viewer cannot keep every viewer's picture restarting
    private const double MostViewerAskGap = 16.0;
    // a keyframe now and then whatever happens, viewers that need one sooner ask. every keyframe pulses the picture
    // soft for a moment and bursts the link, so it stays rare, rarer still with a sweep that mends every viewer anyway
    private const double KeyframeSeconds = 10.0;
    private const double SweepKeyframeSeconds = 30.0;
    private const double StaticKeepAliveSeconds = 0.2;
    // every encoder rate change costs a keyframe, nvenc's live one too, so the encoder changes at most this often
    private const double ReopenGap = 2.0;
    private const double ReopenShift = 0.2;
    // apply cuts immediately, by thinning frames till the encoder follows, or the congested queue keeps growing - xlinka
    private const double CutShift = 0.1;
    // a viewer's delay is judged against its own lowest of these windows, jitter on its path sits in every median
    private const double RiseEpochSeconds = 10.0;
    private const double PreviewSeconds = 1.0 / 30.0;
    private const double PaceSeconds = 0.006;
    private const double PaceTimes = 6.0;
    private const int MinPaceBits = 8_000_000;
    // under this many bits a pixel a frame text goes soft, 1.5 Mbit/s at 1080p30. below it the encoder stays there
    // and the rate is met with fewer frames, each as sharp, so a thin link gets a slower picture and not a blurred one
    private const double ReadableBitsPerPixel = 0.024;
    // thinner than half the frames the motion stops reading and the sweep takes too long to mend a loss
    private const int MostThinning = 2;
    private const double KeyPaceTimes = 2.0;
    private const int MinKeyPaceBits = 1_000_000;
    // loss counts over this many evaluations, half a second each. one window is a handful of pieces at a low rate and
    // a single loss in it read as several percent
    private const int LossWindows = 4;
    // the parity is sized for the loss seen with this much room and remembers a loss for a while, none at all on a
    // path that lost nothing lately. it comes out of the rate, never on top of it, and at most a quarter of the media
    // pieces, past that the loss is the link being full and repair only fills it more
    private const double ParityMargin = 1.25;
    private const double ParityNone = 0.0005;
    private const double ParityRemember = 0.97;
    private const double ParityMost = 0.25;
    // a keyframe lost costs every viewer a round trip, it always has some
    private const double KeyParityLoss = 0.005;

    private sealed class Viewer
    {
        public readonly int[] Received = new int[LossWindows];
        public readonly int[] Lost = new int[LossWindows];
        public int Rise;
        public int Reports;
        public double Seen;
        public int RiseFloor = int.MaxValue;
        public int RiseFloorBefore = int.MaxValue;
        public double RiseEpoch = double.NegativeInfinity;
        public double QuietUntil = double.NegativeInfinity;
        // the last keyframe ask taken during the settle, and whether a picture has landed since it loaded in
        public double SettleAskAt = double.NegativeInfinity;
        public bool Pictured;
        // the next ask taken from it once it is in, and whether it showed a picture since the last one taken
        public double AskAt = double.NegativeInfinity;
        public double AskGap;
        public bool ShownSinceAsk = true;
    }

    private readonly IScreenCastInput _input;
    private readonly ScreenCastPreset _preset;
    private readonly PieceSink _send;
    // one rate follows the slowest viewer, the other the next slowest
    private readonly ScreenCastRate _rate;
    private readonly ScreenCastRate _rateRest;
    private int _readable;
    private readonly Thread _encodeThread;
    private readonly Thread _sendThread;
    private readonly ManualResetEventSlim _stopped = new(false);
    private readonly AutoResetEvent _queued = new(false);
    private readonly ConcurrentQueue<(byte[] Data, int Length, bool Slow)> _outgoing = new();
    private readonly object _viewersGate = new();
    private readonly Dictionary<ulong, Viewer> _viewers = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _queuedBytes;
    // keyframe bytes still waiting at the keyframe pace
    private long _slowBytes;
    // ms on the clock till which an ask is answered by the keyframe already out
    private long _keyCoverUntil;
    private long _hostViewer;
    private volatile bool _stop;
    private volatile bool _keyframeAsked;
    private volatile bool _keyframeNow;
    private volatile int _bitrate;
    // what the encoder is asked for, the rate less the parity's share of it
    private volatile int _encodeBitrate;
    private int _window;
    private double _parityLoss;
    private double _lossSeen;
    private double _parityCredit;
    // parity pieces per media piece lately, the share the encoder leaves room for
    private double _parityShare;
    private LocaleText _problemText = LocaleText.Empty;

    public ScreenCastSender(IScreenCastInput input, ScreenCastQuality quality, PieceSink send)
    {
        _input = input;
        _preset = ScreenCastPreset.For(quality);
        _send = send;
        _rate = new ScreenCastRate(_preset.StartBitrate, _preset.MaxBitrate);
        _rateRest = new ScreenCastRate(_preset.StartBitrate, _preset.MaxBitrate);
        _bitrate = _rate.Current;
        _readable = Readable(_preset.Width, _preset.Height);
        _encodeBitrate = _bitrate;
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
    public int EncodeBitrate => _encodeBitrate;

    private int Readable(int width, int height)
        => (int)System.Math.Min(_preset.MaxBitrate, ReadableBitsPerPixel * width * height * _preset.FrameRate);

    // what the encoder runs at, never under the readable floor while half the frames still meet the rate
    private int EncoderTarget => System.Math.Max(_encodeBitrate, (int)System.Math.Min(_readable, (long)_encodeBitrate * MostThinning));

    // when a guest shares, the host's own viewer. its picture comes straight from the sharer, so its report never
    // shows the host's upload to everyone else and it only counts while it is the only viewer
    public ulong HostViewer
    {
        get => (ulong)Interlocked.Read(ref _hostViewer);
        set => Interlocked.Exchange(ref _hostViewer, (long)value);
    }
    public int FramesSent { get; private set; }
    public int KeyframesSent { get; private set; }
    public int KeyframesAsked { get; private set; }
    public int FramesSkipped { get; private set; }
    // grabs left out to bring the encoder down to the rate before its own change is due
    public int FramesThinned { get; private set; }
    public int RateCuts { get; private set; }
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
        bool asked = false;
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
                viewer.ShownSinceAsk = true;
            }
            counts = now >= viewer.QuietUntil;
            if (counts)
            {
                viewer.Received[_window] += report.Received;
                viewer.Lost[_window] += report.Lost;
                viewer.Rise = System.Math.Max(viewer.Rise, report.Rise);
                viewer.Reports++;
                if (report.WantsKeyframe && now >= viewer.AskAt && _clock.ElapsedMilliseconds >= Interlocked.Read(ref _keyCoverUntil))
                {
                    viewer.AskGap = viewer.ShownSinceAsk ? 0 : System.Math.Clamp(viewer.AskGap * 2, 1.0, MostViewerAskGap);
                    viewer.AskAt = now + viewer.AskGap;
                    viewer.ShownSinceAsk = false;
                    asked = true;
                }
            }
            // once its world is in an ask goes out at once so its first picture is a round trip away, and again every
            // SettleAskSeconds till one lands, a few keyframes a join at most. the rest waits for the settle to end
            else if (!report.Loading && report.WantsKeyframe && !viewer.Pictured && now - viewer.SettleAskAt >= SettleAskSeconds)
            {
                viewer.SettleAskAt = now;
                grant = true;
            }
        }
        if (asked)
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
        double thin = 1.0;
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
                // a keyframe going out at its slower pace has spent the next frames' share, they wait it out
                long backlog = Interlocked.Read(ref _queuedBytes);
                if (backlog * 8.0 > PaceBits * interval * 1.5 || Interlocked.Read(ref _slowBytes) * 8.0 > _bitrate * interval)
                {
                    FramesSkipped++;
                    continue;
                }

                // a rate under the encoder's own is met at once with fewer frames, each as sharp as before, till the
                // encoder's change is due
                if (encoder != null && _encodeBitrate < encoder.Bitrate)
                {
                    thin = System.Math.Min(1.0, thin + (double)_encodeBitrate / encoder.Bitrate);
                    if (thin < 1.0)
                    {
                        FramesThinned++;
                        continue;
                    }
                    thin -= 1.0;
                }
                else
                {
                    thin = 1.0;
                }

                if (!_input.TryGrab(ref rgba, out int width, out int height, out bool changed))
                    continue;
                if (!changed && now - lastEncode < StaticKeepAliveSeconds && encoder != null)
                    continue;

                _preset.Fit(width, height, out int outWidth, out int outHeight);
                bool reopen = encoder == null || outWidth != openWidth || outHeight != openHeight;
                // every rate change costs a keyframe, live or reopened, so small steps wait and pile up. a cut is met
                // by thinning the frames above till the encoder may follow
                if (!reopen && encoder != null)
                {
                    int target = EncoderTarget;
                    bool cut = now - lastOpen >= ReopenGap && target <= encoder.Bitrate * (1.0 - CutShift);
                    bool due = now - lastOpen >= ReopenGap && target >= encoder.Bitrate * (1.0 + ReopenShift);
                    if (cut || due)
                    {
                        if (encoder.LiveBitrate)
                        {
                            encoder.SetBitrate(target);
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
                if (now - lastKey >= (encoder.Refreshes ? SweepKeyframeSeconds : KeyframeSeconds))
                    key = true;

                int length = encoder.Encode(key, ref encoded, out bool isKey);
                // stamped once encoded, a graphics card busy with the game is no queue on the link and no reason to cut
                uint stamped = ScreenCastWire.NowMs();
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
                    // any keyframe answers the asks waiting, a rate change on some encoders makes one too
                    _keyframeAsked = false;
                }
                Queue(frameNumber++, encoded, length, isKey, encoder.Refreshes, stamped);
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
            LumoraLogger.Log($"ScreenCast: share ended, {FramesSent} frames, {KeyframesSent} keyframes ({KeyframesAsked} asked by viewers), {FramesSkipped} grabs skipped, {FramesThinned} thinned, {RateCuts} rate cuts, {ParitySent} parity of {PiecesSent + ParitySent} pieces, last worst loss {WorstLoss * 100f:0.0}% and queue rise {WorstRise} ms");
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
            _readable = Readable(width, height);
            var encoder = ScreenCastEncoder.Open(name, width, height, _preset.FrameRate, EncoderTarget, out string problem);
            if (encoder != null)
            {
                ScreenCastCodecs.Working = name;
                EncoderName = name;
                LumoraLogger.Log($"ScreenCast: encoding {width}x{height} at {_preset.FrameRate} fps, {encoder.Bitrate / 1000} kbit/s with {name}{(encoder.Refreshes ? ", intra sweep" : ", keyframes")}");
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

    private readonly List<(double Windowed, double Newest, double Recent, double Rise, bool Host)> _signals = new();

    // the viewers' loss and queue, and our own queue, decide the next rate and the parity. the host's own viewer sits
    // out while others watch, see HostViewer
    private void Evaluate(double now)
    {
        double worst = 0;
        int worstRise = 0;
        int fresh = 0, others = 0;
        ulong host = HostViewer;
        _signals.Clear();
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
                    double newest = r + l >= 100 ? (double)l / (r + l) : 0;
                    double recent = r + l >= 60 ? (double)l / (r + l) : windowed;
                    int rise = 0;
                    if (viewer.Reports > 0)
                    {
                        if (now - viewer.RiseEpoch >= RiseEpochSeconds)
                        {
                            viewer.RiseFloorBefore = viewer.RiseFloor;
                            viewer.RiseFloor = int.MaxValue;
                            viewer.RiseEpoch = now;
                        }
                        viewer.RiseFloor = System.Math.Min(viewer.RiseFloor, viewer.Rise);
                        rise = viewer.Rise - System.Math.Min(viewer.RiseFloor, viewer.RiseFloorBefore);
                    }
                    worstRise = System.Math.Max(worstRise, rise);
                    bool isHost = host != 0 && user == host;
                    if (!isHost)
                        others++;
                    _signals.Add((windowed, newest, recent, rise, isHost));
                }
                viewer.Rise = 0;
                viewer.Reports = 0;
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
        bool skipHost = others > 0;
        var (windowedWorst, windowedNext) = Follow(static s => s.Windowed, skipHost);
        var (newestWorst, newestNext) = Follow(static s => s.Newest, skipHost);
        var (recentWorst, recentNext) = Follow(static s => s.Recent, skipHost);
        var (riseWorst, riseNext) = Follow(static s => s.Rise, skipHost);
        Viewers = fresh;
        WorstLoss = (float)worst;
        WorstRise = worstRise;
        // measure this queue at the pacing rate, not encoder bitrate, or keyframes cause repeated bitrate cuts.
        // reliable backlog is unrelated, these pieces never queue behind it - xlinka
        double pacedMs = Interlocked.Read(ref _queuedBytes) * 8.0 * 1000.0 / PaceBits;
        int slowest = _rate.Evaluate(now, recentWorst, System.Math.Max(riseWorst, pacedMs));
        int rest = _rateRest.Evaluate(now, recentNext, System.Math.Max(riseNext, pacedMs));
        // the slowest viewer sets the rate, everyone sees the same picture. alone it can take the rate down to half
        // the readable floor, half the frame rate at full sharpness, and a second viewer in trouble takes it further.
        // a viewer whose link cannot carry even that is left behind, its asks further and further apart, the rest
        // keep watching
        int before = _bitrate;
        _bitrate = System.Math.Max(slowest, System.Math.Min(rest, _readable / 2));
        if (_bitrate < before * 0.95)
            RateCuts++;
        bool alone = _bitrate > slowest;
        _lossSeen = System.Math.Max(alone ? System.Math.Max(windowedNext, newestNext) : System.Math.Max(windowedWorst, newestWorst), _lossSeen * ParityRemember);
        _parityLoss = _lossSeen < ParityNone ? 0 : System.Math.Min(_lossSeen * ParityMargin, 0.3);
        // what went out lately as parity, the encoder gets the rest of the rate
        _parityShare = _mediaLately > 0 ? System.Math.Min(ParityMost, _parityLately / _mediaLately) : 0;
        _mediaLately *= 0.8;
        _parityLately *= 0.8;
        _encodeBitrate = (int)(_bitrate / (1.0 + _parityShare));
    }

    private double _mediaLately, _parityLately;

    // one signal over the viewers that count, the largest and the second largest, the largest twice while only one
    // counts
    private (double Worst, double Next) Follow(Func<(double Windowed, double Newest, double Recent, double Rise, bool Host), double> signal, bool skipHost)
    {
        double first = 0, second = 0;
        int counted = 0;
        foreach (var s in _signals)
        {
            if (skipHost && s.Host)
                continue;
            double value = signal(s);
            counted++;
            if (value > first)
            {
                second = first;
                first = value;
            }
            else if (value > second)
            {
                second = value;
            }
        }
        return (first, counted >= 2 ? second : first);
    }

    private void Queue(uint frame, byte[] data, int length, bool key, bool refresh, uint stamped)
    {
        int count = (length + ScreenCastWire.PieceBytes - 1) / ScreenCastWire.PieceBytes;
        if (count > ScreenCastWire.MaxPieces)
        {
            LumoraLogger.Warn($"ScreenCast: a {length} byte frame is over the piece cap, dropped and a keyframe asked");
            _keyframeAsked = true;
            return;
        }
        byte flags = (byte)((key ? ScreenCastWire.FlagKeyframe : 0) | (refresh ? ScreenCastWire.FlagRefresh : 0));
        // asks from here till its last piece is out and a little after are answered by this one
        if (key)
            Interlocked.Exchange(ref _keyCoverUntil, long.MaxValue);
        for (int i = 0; i < count; i++)
        {
            int offset = i * ScreenCastWire.PieceBytes;
            int size = System.Math.Min(ScreenCastWire.PieceBytes, length - offset);
            var piece = ArrayPool<byte>.Shared.Rent(ScreenCastWire.MediaHeader + size);
            ScreenCastWire.WritePiece(piece, new ScreenCastWire.Piece(frame, i, count, flags, stamped));
            Buffer.BlockCopy(data, offset, piece, ScreenCastWire.MediaHeader, size);
            Enqueue(piece, ScreenCastWire.MediaHeader + size, key);
        }
        _mediaLately += count;
        QueueParity(frame, data.AsSpan(0, length), count, flags, stamped, key);
        _queued.Set();
    }

    private void Enqueue(byte[] piece, int length, bool slow)
    {
        _outgoing.Enqueue((piece, length, slow));
        Interlocked.Add(ref _queuedBytes, length);
        if (slow)
            Interlocked.Add(ref _slowBytes, length);
    }

    // right behind the frame's own pieces, a row of every block before the next row so a burst at the end of the
    // frame takes one row from each block and not a whole block's worth. a frame earns a quarter row a piece and
    // keeps a little for the next one, a small frame gets its row only when it has saved up for it
    private void QueueParity(uint frame, ReadOnlySpan<byte> data, int count, byte flags, uint stamped, bool slow)
    {
        _parityCredit = System.Math.Min(_parityCredit + count * ParityMost, System.Math.Max(4.0, count * ParityMost * 2));
        double loss = slow ? System.Math.Max(_parityLoss, KeyParityLoss * ParityMargin) : _parityLoss;
        if (loss <= 0)
            return;
        int blocks = ScreenCastParity.Blocks(count);
        Span<int> wanted = stackalloc int[ScreenCastParity.MaxBlocks];
        Span<int> rows = stackalloc int[ScreenCastParity.MaxBlocks];
        int asked = 0;
        for (int b = 0; b < blocks; b++)
        {
            wanted[b] = ScreenCastParity.Rows(ScreenCastParity.BlockSize(count, blocks, b), loss);
            asked += wanted[b];
        }
        int allowed = System.Math.Min(asked, (int)_parityCredit);
        if (allowed <= 0)
            return;
        _parityCredit -= allowed;
        _parityLately += allowed;
        // short of what the loss asks for, the rows go round the blocks one at a time
        for (int given = 0, b = 0; given < allowed; b = (b + 1) % blocks)
        {
            if (rows[b] < wanted[b])
            {
                rows[b]++;
                given++;
            }
        }
        int most = 0;
        for (int b = 0; b < blocks; b++)
            most = System.Math.Max(most, rows[b]);
        for (int row = 0; row < most; row++)
        {
            for (int b = 0; b < blocks; b++)
            {
                if (row >= rows[b])
                    continue;
                var piece = ArrayPool<byte>.Shared.Rent(ScreenCastWire.MaxParityPayload);
                ScreenCastWire.WriteParity(piece, new ScreenCastWire.ParityPiece(frame, count, flags, stamped, data.Length, blocks, b, row, rows[b]));
                ScreenCastParity.Encode(data, count, blocks, b, row, ScreenCastWire.PieceBytes,
                    piece.AsSpan(ScreenCastWire.ParityHeader, ScreenCastWire.PieceBytes));
                Enqueue(piece, ScreenCastWire.MaxParityPayload, slow);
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

    // an ordinary frame fits the burst and goes at once. a keyframe goes at about twice the rate, the host copies it
    // to every viewer as it comes and a viewer's queue there drops what runs past a tenth of a second
    private double PaceBits => System.Math.Max(MinPaceBits, _bitrate * PaceTimes);
    private double KeyPaceBits => System.Math.Max(MinKeyPaceBits, _bitrate * KeyPaceTimes);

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
                bool slow = _outgoing.TryPeek(out var head) && head.Slow;
                double bytesPerSecond = (slow ? KeyPaceBits : PaceBits) / 8.0;
                double burst = slow ? ScreenCastWire.MaxParityPayload : System.Math.Max(ScreenCastWire.MaxParityPayload * 2, bytesPerSecond * PaceSeconds);
                tokens = System.Math.Min(tokens + bytesPerSecond * (now - last), burst);
                last = now;
                while (tokens > 0 && _outgoing.TryPeek(out var peek) && peek.Slow == slow && _outgoing.TryDequeue(out var piece))
                {
                    Interlocked.Add(ref _queuedBytes, -piece.Length);
                    if (piece.Slow && Interlocked.Add(ref _slowBytes, -piece.Length) <= 0)
                        Interlocked.Exchange(ref _keyCoverUntil, _clock.ElapsedMilliseconds + (long)(KeyCoverSeconds * 1000));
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
