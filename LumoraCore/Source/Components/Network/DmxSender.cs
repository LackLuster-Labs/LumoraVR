// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Components.Network;

// send nothing until consent and the first channel write so opening a sender cannot black out fixtures
// sync-held senders release together before the sync packet - xlinka
public abstract class DmxSender : DmxHandler
{
    private const string NotHandling = "This machine is not handling this sender";

    private static readonly DmxWindow SyncsOverall = new(DmxRules.MaxSyncsPerSecondOverall, 1);

    // world thread, all worlds
    private static readonly List<DmxSender> Running = new();

    // blank means the transport's default. stored in canonical form so an allow covers that device and no lookup can move it
    public readonly Sync<string> TargetAddress = new();

    // max packets per second, 1 to 44, clamped to 44 whatever is written
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float> Rate = new(DmxRules.MaxPacketsPerSecond);

    // changes wait for Send Sync. nothing goes out before the first, after it the last synced frame repeats
    public readonly Sync<bool> HoldForSync = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<bool> IsSending = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> ConnectionError = new();

    private readonly byte[] _frame = new byte[DmxRules.ChannelCount];
    private readonly byte[] _committed = new byte[DmxRules.ChannelCount];
    private CancellationTokenSource? _stop;
    private UdpSender? _syncSocket;
    private IPEndPoint? _syncSocketTo;
    private UdpSender? _sender;
    private string? _error;
    private string? _target;
    private AccessTarget[]? _allowances;
    private uint _paceKey;
    private int _universe;
    private int _slot = -1;
    private bool _handling;
    private bool _dirty;
    private bool _touched;
    private bool _sentAny;
    private bool _takenBack;
    private int _repeatsLeft;
    private byte _sequence;
    private long _lastSent;
    private bool _everCommitted;
    private bool _syncWanted;
    private bool _syncAsking;
    private string? _syncError;
    private AccessTarget? _syncAllowed;

    protected readonly record struct DmxRoute(IPEndPoint To, AccessTarget Allowance, string Shown, uint PaceKey);

    // sync destination. OwnYes = reaches beyond the send target so needs its own allow, Broadcast = the socket needs
    // broadcast enabled
    protected readonly record struct SyncRoute(IPEndPoint To, AccessTarget? OwnYes, bool Broadcast, string Shown, uint PaceKey);

    protected abstract int FirstUniverse { get; }

    protected abstract int LastUniverse { get; }

    // extra repeats of a change before falling back to the keep-alive
    protected virtual int RepeatsAfterChange => 0;

    // false with the reason in problem
    protected abstract bool TryRoute(string? address, int universe, out DmxRoute route, out string problem);

    protected abstract byte[] BuildFrame(byte sequence, int universe, ReadOnlySpan<byte> channels);

    protected abstract byte NextSequence(byte sequence);

    // sent three times when the sender stops, null sends nothing
    protected virtual byte[]? BuildGoodbye(byte sequence, int universe, ReadOnlySpan<byte> channels) => null;

    protected abstract bool TrySyncRoute(out SyncRoute route, out string problem);

    protected abstract byte[] BuildSync();

    // senders with the same group share one sync, per world
    protected virtual int SyncGroup => 0;

    protected virtual void Pumped(long now)
    {
    }

    protected static uint NumberOf(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    // parses a target device, canonical form only
    internal static bool TryParseDevice(string? address, out IPAddress device, out string problem)
    {
        device = IPAddress.None;
        problem = string.Empty;
        if (string.IsNullOrEmpty(address))
        {
            problem = "The sender has no address";
            return false;
        }
        if (!IPAddress.TryParse(address, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork || parsed.ToString() != address)
        {
            problem = $"{address} is not an IPv4 address written out";
            return false;
        }
        if (!DmxRules.MayReach(parsed))
        {
            problem = $"{address} is not on this computer or its local network";
            return false;
        }
        device = parsed;
        return true;
    }

    private bool UniverseInRange => Universe.Value >= FirstUniverse && Universe.Value <= LastUniverse;

    protected override bool IsConfigurationValid => UniverseInRange && TryRoute(TargetAddress.Value, Universe.Value, out _, out _);

    protected override bool IsHandling => _handling;

    protected override IReadOnlyList<AccessTarget>? Allowances => _allowances;

    protected bool IsOpen => _sender is { IsOpen: true };

    // where the open socket actually points. a script write to TargetAddress lands before this frames components and
    // the socket moves after them, so use this not the bloody field
    protected string? RunningTarget => _target;

    protected UdpSender? RunningSocket => _sender;

    // sends prebuilt bytes on the sender's socket in its turn. false when not open or over the rate limit
    protected bool PostToTarget(byte[] packet) => _sender is { IsOpen: true } sender && sender.TrySend(packet);

    protected byte TakeSequence()
    {
        _sequence = NextSequence(_sequence);
        return _sequence;
    }

    protected uint PaceKey => _paceKey;

    // universe the bytes on the wire are for
    protected int RunningUniverse => _universe;

    protected bool RanSomething => _sentAny;

    public override void OnInit()
    {
        base.OnInit();
        Universe.Value = FirstUniverse;
    }

    protected override void StartHandling()
    {
        if (!TryRoute(TargetAddress.Value, Universe.Value, out var route, out _))
            return;
        _handling = true;
        _target = TargetAddress.Value;
        _universe = Universe.Value;
        _paceKey = route.PaceKey;
        _dirty = _touched;
        _repeatsLeft = 0;
        _sentAny = false;
        _error = null;
        _everCommitted = false;
        _syncWanted = false;
        _syncAsking = false;
        _syncError = null;
        _syncAllowed = null;
        SetStatus(ConnectionError, string.Empty);
        var world = AccessWorld.Of(World);
        var allowance = route.Allowance.In(world);
        _allowances = new[] { allowance };
        NoteAsking();
        var stop = new CancellationTokenSource();
        _stop = stop;
        string? stated = AccessReason.Value;
        lock (Running)
            Running.Add(this);
        _ = Task.Run(() => OpenAsync(route, allowance, world.Name, stated, stop));
    }

    private async Task OpenAsync(DmxRoute route, AccessTarget allowance, string worldName, string? stated, CancellationTokenSource stop)
    {
        UdpSender? sender = null;
        string? error = null;
        int slot = -1;
        try
        {
            if (AttachedNetworks.IsBroadcast(route.To.Address))
                error = $"{route.To.Address} is the broadcast address of a network";
            else
            {
                var answer = await Access.AskAsync(allowance, Asker, worldName, stated, stop.Token).ConfigureAwait(false);
                if (answer != WebAccessAnswer.Allowed)
                {
                    error = answer == WebAccessAnswer.Denied
                        ? $"Sending to {route.Shown} was denied"
                        : $"Sending to {route.Shown} was not answered";
                }
                else if (!DmxUniverses.TryTake(out slot))
                    error = DmxUniverses.TooMany;
                else if ((sender = UdpSender.Open(route.To, 0, allowBroadcast: false, out error)) == null)
                {
                    DmxUniverses.Release(slot);
                    slot = -1;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var world = World;
        Action letGo = () =>
        {
            sender?.Dispose();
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
            _sender = sender;
            _slot = slot;
            _error = error;
            NoteAnswered(sender != null);
        }, letGo);
    }

    protected override void UpdateConfiguration()
    {
        if (TargetAddress.Value == _target && Universe.Value == _universe)
            return;
        StopHandling();
        StartHandling();
    }

    protected override void AccessChanged()
    {
        _takenBack = true;
        base.AccessChanged();
        _takenBack = false;
    }

    protected override void StopHandling()
    {
        _handling = false;
        _stop?.Cancel();
        _stop = null;
        lock (Running)
            Running.Remove(this);
        // no goodbye packets once the allow is revoked
        if (_sender != null && _sentAny && !_takenBack)
            SayGoodbye(_sender);
        Stopping(_takenBack);
        _sender?.Dispose();
        _sender = null;
        _syncSocket?.Dispose();
        _syncSocket = null;
        _syncSocketTo = null;
        DmxUniverses.Release(_slot);
        _slot = -1;
        _error = null;
        _target = null;
        _syncWanted = false;
        _syncAsking = false;
        _syncAllowed = null;
        SetStatus(IsSending, false);
        SetStatus(ConnectionError, string.Empty);
    }

    // socket still open. takenBack = send nothing more
    protected virtual void Stopping(bool takenBack)
    {
    }

    // rate limited so toggling a sender in a loop sends only a few a second
    private void SayGoodbye(UdpSender sender)
    {
        if (!DmxPace.TryTake(_paceKey, DmxPace.GoodbyeLane(_universe), DmxRules.GoodbyesPerSecond))
            return;
        for (int i = 0; i < 3; i++)
        {
            _sequence = NextSequence(_sequence);
            if (BuildGoodbye(_sequence, _universe, _frame) is not { } goodbye)
                return;
            sender.TrySend(goodbye);
        }
    }

    protected override void ClearStatus()
    {
        SetStatus(IsSending, false);
        SetStatus(ConnectionError, string.Empty);
    }

    // held until the allow is answered, dropped on deny. null when taken, else the reason. world thread
    public string? SetChannel(int channel, byte value)
    {
        if (Refusal() is { } why)
            return why;
        if (!DmxRules.IsChannel(channel))
            return $"Channel {channel} is not one of 1 to {DmxRules.ChannelCount}";
        _touched = true;
        if (_frame[channel - 1] != value)
        {
            _frame[channel - 1] = value;
            _dirty = true;
        }
        return null;
    }

    // all or nothing
    public string? SetChannels(int startChannel, ReadOnlySpan<byte> values)
    {
        if (Refusal() is { } why)
            return why;
        if (!DmxRules.IsChannel(startChannel) || startChannel - 1 + values.Length > DmxRules.ChannelCount)
            return $"{values.Length} channels from {startChannel} do not fit in 1 to {DmxRules.ChannelCount}";
        if (values.Length == 0)
            return null;
        _touched = true;
        var into = _frame.AsSpan(startChannel - 1, values.Length);
        if (!into.SequenceEqual(values))
        {
            values.CopyTo(into);
            _dirty = true;
        }
        return null;
    }

    // one value over first..last inclusive, all or nothing
    public string? FillChannels(int firstChannel, int lastChannel, byte value)
    {
        if (Refusal() is { } why)
            return why;
        if (!DmxRules.IsChannel(firstChannel) || !DmxRules.IsChannel(lastChannel) || lastChannel < firstChannel)
            return $"Channels {firstChannel} to {lastChannel} are not a run within 1 to {DmxRules.ChannelCount}";
        _touched = true;
        var into = _frame.AsSpan(firstChannel - 1, lastChannel - firstChannel + 1);
        if (into.IndexOfAnyExcept(value) >= 0)
        {
            into.Fill(value);
            _dirty = true;
        }
        return null;
    }

    // current local values, sent or not. false except on the handling machine
    public bool TryReadBack(int startChannel, Span<byte> into)
    {
        if (!ShouldBeHandling || !DmxRules.IsRun(startChannel, into.Length))
            return false;
        _frame.AsSpan(startChannel - 1, into.Length).CopyTo(into);
        return true;
    }

    // next due frame releases every sender in this world held for the same sync, then sends the sync
    // asking again before then is the same request. null when taken, else the reason
    public string? RequestSync()
    {
        if (Refusal() is { } why)
            return why;
        if (_syncError is { } refused)
        {
            // re-asked in case the user changed it in settings, an existing answer returns at once
            _syncError = null;
            _syncWanted = true;
            return refused;
        }
        if (!TrySyncRoute(out _, out string problem))
            return problem;
        _syncWanted = true;
        return null;
    }

    private string? Refusal()
    {
        if (!ShouldBeHandling)
            return NotHandling;
        if (!_handling)
            return ConfigurationProblem;
        return string.IsNullOrEmpty(_error) ? null : _error;
    }

    protected string? RefusalToSearch => ShouldBeHandling ? null : NotHandling;

    protected string? RefusalToSend => Refusal() ?? (IsOpen ? null : "The sender is not open yet");

    private string ConfigurationProblem
    {
        get
        {
            if (!TryRoute(TargetAddress.Value, Universe.Value, out _, out string problem))
                return problem;
            return $"Universe {Universe.Value} is not one of {FirstUniverse} to {LastUniverse}";
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!ShouldBeHandling)
            return;
        if (!_handling)
        {
            SetStatus(IsSending, false);
            SetStatus(ConnectionError, ConfigurationProblem);
            return;
        }
        PushValues();
        bool open = _sender is { IsOpen: true };
        SetStatus(IsSending, open);
        if (!open)
        {
            SetStatus(ConnectionError, _error ?? string.Empty);
            return;
        }
        SetStatus(ConnectionError, _sender!.LastError);
        long now = Stopwatch.GetTimestamp();
        Pump(now);
        PumpSync(now);
        Pumped(now);
    }

    private void PushValues()
    {
        foreach (var value in Values)
        {
            if (value.IsOn && value.Push(_frame))
            {
                _dirty = true;
                _touched = true;
            }
        }
    }

    private void Pump(long now)
    {
        if (!_touched)
            return;
        // held means only the last synced frame repeats, nothing before the first sync
        bool held = HoldForSync.Value;
        if (held && !_everCommitted)
            return;
        bool changed = _dirty && !held;
        if (!changed && _repeatsLeft == 0 && Stopwatch.GetElapsedTime(_lastSent, now).TotalSeconds < DmxRules.KeepAliveSeconds)
            return;
        float rate = DmxRules.Clamped(Rate.Value, DmxRules.MaxPacketsPerSecond);
        if (!DmxPace.TryTake(_paceKey, _universe, rate))
            return;
        byte sequence = NextSequence(_sequence);
        if (!_sender!.TrySend(BuildFrame(sequence, _universe, held ? _committed : _frame)))
            return;
        _sequence = sequence;
        if (changed)
        {
            _repeatsLeft = RepeatsAfterChange;
            _dirty = false;
            _frame.CopyTo(_committed, 0);
            _everCommitted = true;
        }
        else if (_repeatsLeft > 0)
            _repeatsLeft--;
        _sentAny = true;
        _lastSent = now;
    }

    private void PumpSync(long now)
    {
        if (!_syncWanted || _syncAsking)
            return;
        if (!TrySyncRoute(out var mine, out string problem))
        {
            _syncWanted = false;
            _syncError = problem;
            return;
        }
        List<DmxSender> group;
        lock (Running)
            group = Running.Where(s => ReferenceEquals(s.World, World) && s.SyncGroup == SyncGroup && s._sender is { IsOpen: true } && s.HoldForSync.Value).ToList();
        // one sync per destination the held senders reach, a rig can span two networks
        var routes = new List<(DmxSender Owner, SyncRoute Route)> { (this, mine) };
        foreach (var member in group)
        {
            if (member.TrySyncRoute(out var other, out _) && !routes.Any(known => known.Route.To.Equals(other.To)))
                routes.Add((member, other));
        }
        foreach (var (_, route) in routes)
        {
            if (route.OwnYes is { } own && _syncAllowed != own)
            {
                AskForSync(own, route);
                return;
            }
            if (!DmxPace.IsDue(route.PaceKey, DmxPace.SyncLane))
                return;
        }
        // also paced per sender, each new sync universe is a new destination and a loop walking them mustnt get a
        // fresh budget every time
        if (!DmxPace.IsDue(_paceKey, DmxPace.SenderSyncLane))
            return;
        foreach (var member in group)
        {
            if (member._touched && member._dirty && !DmxPace.IsDue(member._paceKey, member._universe))
                return;
        }
        DmxPace.TryTake(_paceKey, DmxPace.SenderSyncLane, DmxRules.MaxSyncsPerSecond);
        _syncWanted = false;
        var flushed = new List<Task>(group.Count);
        foreach (var member in group)
            member.Commit(now, flushed);
        var packets = new List<(UdpSender Socket, byte[] Packet)>(routes.Count);
        foreach (var (owner, route) in routes)
        {
            if (!SyncsOverall.TryTake())
                break;
            DmxPace.TryTake(route.PaceKey, DmxPace.SyncLane, DmxRules.MaxSyncsPerSecond);
            if (owner.SocketFor(route) is { } socket)
                packets.Add((socket, owner.BuildSync()));
        }
        // levels must go out first, each sender has its own socket and queue
        if (flushed.Count == 0)
            PostSyncs(packets);
        else
            Task.WhenAll(flushed).ContinueWith(_ => PostSyncs(packets), TaskScheduler.Default);
    }

    private static void PostSyncs(List<(UdpSender Socket, byte[] Packet)> packets)
    {
        foreach (var (socket, packet) in packets)
            socket.TrySend(packet);
    }

    // sends the sender's current frame once for the following sync to release
    private void Commit(long now, List<Task> flushed)
    {
        if (!_touched || !_dirty)
            return;
        float rate = DmxRules.Clamped(Rate.Value, DmxRules.MaxPacketsPerSecond);
        if (!DmxPace.TryTake(_paceKey, _universe, rate))
            return;
        byte sequence = NextSequence(_sequence);
        if (!_sender!.TrySend(BuildFrame(sequence, _universe, _frame)))
            return;
        _sequence = sequence;
        _frame.CopyTo(_committed, 0);
        _everCommitted = true;
        _dirty = false;
        _repeatsLeft = RepeatsAfterChange;
        _sentAny = true;
        _lastSent = now;
        flushed.Add(_sender.WhenSent());
    }

    private void AskForSync(AccessTarget own, SyncRoute route)
    {
        // not marked as asking, that pauses the watch on existing allows and a prompt can stay up two minutes
        // the answer cant read as a change, it isnt in the allowances till it arrives
        _syncAsking = true;
        var allowance = own.In(AccessWorld.Of(World));
        var stop = _stop;
        if (stop == null)
            return;
        Access.AskAsync(allowance, Asker, World.Name, AccessReason.Value, stop.Token).ContinueWith(done =>
        {
            if (stop.IsCancellationRequested || !done.IsCompletedSuccessfully || World is not { IsDisposed: false } world)
                return;
            world.RunSynchronously(() =>
            {
                if (stop.IsCancellationRequested || IsDestroyed)
                    return;
                _syncAsking = false;
                if (done.Result == WebAccessAnswer.Allowed)
                {
                    _syncAllowed = own;
                    _allowances = new[] { _allowances![0], allowance };
                }
                else
                {
                    _syncWanted = false;
                    _syncError = done.Result == WebAccessAnswer.Denied
                        ? $"Syncing {route.Shown} was denied"
                        : $"Syncing {route.Shown} was not answered";
                }
                NoteAnswered(_sender != null);
            });
        }, TaskScheduler.Default);
    }

    // reuse the sender's socket when it already goes there, else a sync socket kept until the sender stops or the
    // sync target moves
    private UdpSender? SocketFor(in SyncRoute route)
    {
        if (_sender != null && TryRoute(_target, _universe, out var own, out _) && own.To.Equals(route.To))
            return _sender;
        if (_syncSocket != null && route.To.Equals(_syncSocketTo))
            return _syncSocket;
        // one sync socket at a time, a loop walking the sync universe must not use up what the machine allows
        _syncSocket?.Dispose();
        _syncSocket = UdpSender.Open(route.To, 0, route.Broadcast, out _);
        _syncSocketTo = route.To;
        return _syncSocket;
    }
}
