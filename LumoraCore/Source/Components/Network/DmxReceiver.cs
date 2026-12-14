// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Components.Network;

// copy channels on the port thread and merge at most 44 times per second
// short packets retain unsent channels and highest-value merge avoids competing-source flicker - xlinka
public abstract class DmxReceiver : DmxHandler, IUdpConsumer
{
    // max On Universe Changed events per second, 1 to 44. a delayed change isn't lost, it fires when due
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> ChangeEventsPerSecond = new(DmxRules.DefaultChangeEventsPerSecond);

    public readonly Sync<DmxMergeMode> MergeMode = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<bool> IsListening = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> ConnectionError = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> LastSender = new();

    // world thread. first and last changed channel since the last event, 1 to 512
    public event Action<int, int>? UniverseChanged;

    // world thread. address, source name, and true if it announced a stop, false if it went quiet
    public event Action<string, string, bool>? SourceLost;

    private readonly record struct LostSource(string Address, string Name, bool Stopped);

    // under FrameLock
    private readonly byte[] _latest = new byte[DmxRules.ChannelCount];
    private bool _fresh;
    private IPAddress? _latestFrom;
    private long _heardAt;
    private long _order;
    private DmxSourceTable? _table;
    private bool _anyLevels;
    private volatile DmxMergeMode _modeNow;

    private readonly DmxInbox<LostSource> _lost = new(DmxRules.WaitingSourceEvents, DmxRules.SourceEventsPerSecond);
    private readonly byte[] _frame = new byte[DmxRules.ChannelCount];
    private bool _hasFrame;
    private bool _valuesWaiting;
    private long _applyDue;
    private long _eventDue;
    private long _sweepDue;
    private int _changedFirst;
    private int _changedLast;
    private IPAddress? _shownFrom;
    private string _lastLostAddress = string.Empty;
    private bool _lastLostStopped;

    private volatile int _wantedUniverse = -1;
    private AccessTarget[]? _allowances;
    private CancellationTokenSource? _stop;
    private UdpLease? _lease;
    private UdpLease? _portLease;
    private string? _error;
    private volatile string? _portProblem;
    private int _universe;
    private int _slot = -1;
    private volatile int _bindIndex;
    private bool _handling;
    private long _badPackets;

    protected object FrameLock { get; } = new();

    // universe the port thread listens for, -1 when none
    protected int WantedUniverse => _wantedUniverse;

    // set as soon as the port is held, before the world thread is told
    protected UdpLease? PortLease => Volatile.Read(ref _portLease);

    protected int BindIndex => _bindIndex;

    protected abstract AccessScope ReceiveScope { get; }

    protected abstract int ListenPort { get; }

    protected abstract int FirstUniverse { get; }

    protected abstract int LastUniverse { get; }

    // max sources merged at once, extras are ignored until one drops
    protected abstract int MaxSources { get; }

    // silence this long and a source counts as gone
    protected abstract double SourceLostSeconds { get; }

    // under FrameLock
    private protected DmxSourceTable Sources => _table ??= new DmxSourceTable(MaxSources);

    // port thread, no world access, the span is invalid after return
    protected abstract void Take(ReadOnlySpan<byte> datagram, IPAddress from);

    // off the frame, right after the port is held. returns a non-fatal problem or null
    protected virtual string? PortHeld(UdpLease lease, int universe) => null;

    // under FrameLock, clears the transport's own per-source state
    protected virtual void ForgetSources()
    {
    }

    // under FrameLock, periodic on the world thread, for the transport's clock-based timeouts
    protected virtual void Sweep(long now)
    {
    }

    public long BadPackets => Interlocked.Read(ref _badPackets);

    public bool HasFrame => _hasFrame;

    protected override bool IsConfigurationValid => Universe.Value >= FirstUniverse && Universe.Value <= LastUniverse;

    protected override bool IsHandling => _handling;

    protected override IReadOnlyList<AccessTarget>? Allowances => _allowances;

    public override void OnInit()
    {
        base.OnInit();
        Universe.Value = FirstUniverse;
    }

    protected void CountBad() => Interlocked.Increment(ref _badPackets);

    protected override void StartHandling()
    {
        _handling = true;
        _universe = Universe.Value;
        _error = null;
        _portProblem = null;
        Forget();
        _wantedUniverse = _universe;
        SetStatus(ConnectionError, string.Empty);
        var stop = new CancellationTokenSource();
        _stop = stop;
        int port = ListenPort;
        var target = AccessTarget.OnLocalPort(ReceiveScope, port).In(AccessWorld.Of(World));
        _allowances = new[] { target };
        NoteAsking();
        int universe = _universe;
        Access.AskAsync(target, Asker, World.Name, AccessReason.Value, stop.Token)
            .ContinueWith(done => Answered(done, port, universe, stop), TaskScheduler.Default);
    }

    private void Answered(Task<WebAccessAnswer> done, int port, int universe, CancellationTokenSource stop)
    {
        if (stop.IsCancellationRequested || !done.IsCompletedSuccessfully)
            return;
        UdpLease? lease = null;
        string? error = null;
        int slot = -1;
        switch (done.Result)
        {
            case WebAccessAnswer.Allowed:
                if (!DmxUniverses.TryTake(out slot))
                    error = DmxUniverses.TooMany;
                else
                {
                    _bindIndex = slot + 1;
                    lease = UdpPorts.Join(port, this, out error);
                    if (lease == null)
                    {
                        DmxUniverses.Release(slot);
                        slot = -1;
                    }
                    else
                    {
                        if (!stop.IsCancellationRequested)
                            Volatile.Write(ref _portLease, lease);
                        _portProblem = PortHeld(lease, universe);
                    }
                }
                break;
            case WebAccessAnswer.Denied:
                error = $"Listening on port {port} was denied";
                break;
            default:
                error = $"Listening on port {port} was not answered";
                break;
        }
        var world = World;
        Action letGo = () =>
        {
            lease?.Dispose();
            DmxUniverses.Release(slot);
        };
        if (world == null || world.IsDisposed)
        {
            letGo();
            return;
        }
        Deliver(world, stop.Token, () =>
        {
            if (stop.IsCancellationRequested || IsDestroyed)
            {
                letGo();
                return;
            }
            _lease = lease;
            _slot = slot;
            _error = error;
            Volatile.Write(ref _portLease, lease);
            NoteAnswered(lease != null);
        }, letGo);
    }

    protected override void UpdateConfiguration()
    {
        if (_universe == Universe.Value)
            return;
        StopHandling();
        StartHandling();
    }

    protected override void StopHandling()
    {
        _handling = false;
        _wantedUniverse = -1;
        _stop?.Cancel();
        _stop = null;
        Volatile.Write(ref _portLease, null);
        _lease?.Dispose();
        _lease = null;
        DmxUniverses.Release(_slot);
        _slot = -1;
        _error = null;
        _portProblem = null;
        Forget();
        ClearStatus();
    }

    protected override void ClearStatus()
    {
        SetStatus(IsListening, false);
        SetStatus(ConnectionError, string.Empty);
        SetStatus(LastSender, string.Empty);
    }

    private void Forget()
    {
        lock (FrameLock)
        {
            Array.Clear(_latest);
            _fresh = false;
            _latestFrom = null;
            _heardAt = 0;
            _order = 0;
            _anyLevels = false;
            _table?.Clear();
            ForgetSources();
        }
        _lost.Clear();
        Array.Clear(_frame);
        _hasFrame = false;
        _shownFrom = null;
        _changedFirst = 0;
        _changedLast = 0;
        _lastLostAddress = string.Empty;
        _lastLostStopped = false;
    }

    protected override void ValuesChanged() => _valuesWaiting = true;

    // 1 to 512. false except on the handling machine, or before anything was heard
    public bool TryRead(int channel, out byte value)
    {
        value = 0;
        if (!ShouldBeHandling || !_hasFrame || !DmxRules.IsChannel(channel))
            return false;
        value = _frame[channel - 1];
        return true;
    }

    public bool TryCopy(Span<byte> into)
    {
        if (!ShouldBeHandling || !_hasFrame || into.Length < _frame.Length)
            return false;
        _frame.CopyTo(into);
        return true;
    }

    // false too when the run doesn't fit
    public bool TryReadRun(int startChannel, Span<byte> into)
    {
        if (!ShouldBeHandling || !_hasFrame || !DmxRules.IsRun(startChannel, into.Length))
            return false;
        _frame.AsSpan(startChannel - 1, into.Length).CopyTo(into);
        return true;
    }

    // source count and seconds since any was heard, -1 if never. 0 and -1 except on the handling machine
    public void ReadSources(out int count, out double secondsSinceHeard)
    {
        count = 0;
        secondsSinceHeard = -1;
        if (!ShouldBeHandling)
            return;
        lock (FrameLock)
        {
            count = _table?.Count ?? 0;
            if (_heardAt != 0)
                secondsSinceHeard = Stopwatch.GetElapsedTime(_heardAt).TotalSeconds;
        }
    }

    public string LastLostAddress => _lastLostAddress;

    public bool LastLostStopped => _lastLostStopped;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!ShouldBeHandling)
            return;
        bool listening = _lease is { IsListening: true };
        SetStatus(IsListening, listening);
        if (!listening)
        {
            SetStatus(ConnectionError, _error ?? string.Empty);
            return;
        }
        SetStatus(ConnectionError, _portProblem ?? string.Empty);
        long now = Stopwatch.GetTimestamp();
        SweepSources(now);
        ApplyLatest(now);
        RaiseChange(now);
        if (_lost.TryTake(now, out var lost))
        {
            _lastLostAddress = lost.Address;
            _lastLostStopped = lost.Stopped;
            SourceLost?.Invoke(lost.Address, lost.Name, lost.Stopped);
        }
    }

    private void SweepSources(long now)
    {
        if (now < _sweepDue)
            return;
        _sweepDue = now + (long)(Stopwatch.Frequency * DmxRules.SourceSweepSeconds);
        lock (FrameLock)
        {
            if (_table == null)
                return;
            // sweep first so frames a sync timeout releases count as heard before the same silence drops their source
            Sweep(now);
            for (int i = _table.Count - 1; i >= 0; i--)
            {
                if (Stopwatch.GetElapsedTime(_table.At(i).Heard, now).TotalSeconds >= SourceLostSeconds)
                    DropSource(i, stopped: false);
            }
        }
    }

    // under FrameLock. remaining sources take over at once, with none left the frame holds its last state
    protected void DropSource(int index, bool stopped)
    {
        var source = Sources.At(index);
        _lost.Post(new LostSource(source.From?.ToString() ?? string.Empty, source.Name, stopped));
        // its last unmerged levels still count, merge them before removing so the held state is what it sent last
        if (_fresh)
            Sources.Merge(_latest, _modeNow);
        Sources.RemoveAt(index);
        if (Sources.Count > 0)
            _fresh = true;
    }

    private void ApplyLatest(long now)
    {
        bool fresh = false;
        IPAddress? from = null;
        if (now >= _applyDue)
        {
            var mode = MergeMode.Value;
            _modeNow = mode;
            lock (FrameLock)
            {
                // priorities with no levels from anyone yet are not a frame
                if (_fresh && !_anyLevels)
                    _fresh = false;
                if (_fresh)
                {
                    _fresh = false;
                    fresh = true;
                    from = _latestFrom;
                    Sources.Merge(_latest, mode);
                    NoteMoved();
                    _latest.CopyTo(_frame, 0);
                }
            }
        }
        if (fresh)
        {
            _hasFrame = true;
            _applyDue = now + (long)(Stopwatch.Frequency / (double)DmxRules.MaxPacketsPerSecond);
            if (from != null && !from.Equals(_shownFrom))
            {
                _shownFrom = from;
                SetStatus(LastSender, from.ToString());
            }
        }
        if (!_hasFrame || !(fresh || _valuesWaiting))
            return;
        _valuesWaiting = false;
        foreach (var value in Values)
        {
            if (value.IsOn)
                value.Pull(_frame);
        }
    }

    private void NoteMoved()
    {
        for (int i = 0; i < _frame.Length; i++)
        {
            if (_frame[i] == _latest[i])
                continue;
            if (_changedFirst == 0 || i + 1 < _changedFirst)
                _changedFirst = i + 1;
            if (i + 1 > _changedLast)
                _changedLast = i + 1;
        }
    }

    private void RaiseChange(long now)
    {
        if (_changedLast == 0)
            return;
        var listeners = UniverseChanged;
        if (listeners != null)
        {
            if (now < _eventDue)
                return;
            float rate = DmxRules.Clamped(ChangeEventsPerSecond.Value, DmxRules.MaxChangeEventsPerSecond);
            _eventDue = now + (long)(Stopwatch.Frequency / (double)rate);
            listeners(_changedFirst, _changedLast);
        }
        _changedFirst = 0;
        _changedLast = 0;
    }

    // under FrameLock, port thread. stores a source's levels for the next merge
    private protected void Feed(DmxSourceTable.Source source, ReadOnlySpan<byte> channels, IPAddress from, long now)
    {
        channels.CopyTo(source.Channels);
        source.Length = System.Math.Max(source.Length, channels.Length);
        source.From = from;
        source.Heard = now;
        source.Order = ++_order;
        _anyLevels = true;
        _fresh = true;
        _latestFrom = from;
        _heardAt = now;
    }

    // under FrameLock. marks the source heard without changing any level
    private protected void NoteHeard(DmxSourceTable.Source source, IPAddress from, long now)
    {
        source.From = from;
        source.Heard = now;
        _heardAt = now;
    }

    // under FrameLock. priorities changed so the same levels merge differently
    protected void MarkFresh() => _fresh = true;

    // under FrameLock
    protected bool HeardWithin(double seconds, long now)
        => _heardAt != 0 && Stopwatch.GetElapsedTime(_heardAt, now).TotalSeconds < seconds;

    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from) => Take(datagram, from);
}
