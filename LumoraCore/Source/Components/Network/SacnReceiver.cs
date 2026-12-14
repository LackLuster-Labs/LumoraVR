// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Sacn;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Network;

// derive universe from the packet and apply per-channel priority overrides from start code 0xDD
// ignore preview data by default because received values can drive live output - xlinka
[ComponentCategory("Network/sACN")]
public sealed class SacnReceiver : DmxReceiver
{
    // caps floods of made up sources
    private const int MaxHeardSources = 16;

    private const int LateWindow = 20;

    private const double SyncGroupChangeSeconds = 1;

    private sealed class Nobody : IUdpConsumer
    {
        public void Received(ReadOnlySpan<byte> datagram, IPAddress from)
        {
        }
    }

    // also take preview data, which the sender marks not for live output
    public readonly Sync<bool> AcceptPreview = new();

    // listen for universe discovery packets, for Known Universes
    public readonly Sync<bool> ListenForUniverses = new();

    private volatile bool _seesPreview;

    private struct HeardSync
    {
        public int Address;
        public long At;
    }

    // under FrameLock. small ring, a source naming endless addresses only pushes out the oldest
    private readonly HeardSync[] _heardSyncs = new HeardSync[8];
    private int _nextHeardSync;
    private int _syncGroupWanted;

    // world thread
    private int _syncGroupHeld;
    private long _syncGroupChanged;
    private volatile bool _watchWanted;

    // guards the fields below. a task stores what it opens here, or disposes it if overtaken
    private readonly object _groupsLock = new();
    private UdpLease? _syncGroup;
    private SacnDiscoveryWatch? _watch;
    private int _groupsEpoch;
    private int _watchEpoch;

    protected override AccessScope ReceiveScope => AccessScope.SacnReceive;

    protected override int ListenPort => SacnProtocol.Port;

    protected override int FirstUniverse => SacnProtocol.MinUniverse;

    protected override int LastUniverse => SacnProtocol.MaxUniverse;

    protected override int MaxSources => MaxHeardSources;

    protected override double SourceLostSeconds => SacnProtocol.DataLossSeconds;

    protected override string? PortHeld(UdpLease lease, int universe)
        => lease.JoinGroup(SacnProtocol.GroupOf(universe)) ? null : $"Could not join the multicast group of universe {universe}: only what is sent straight to this machine will arrive";

    protected override void ForgetSources()
    {
        _syncGroupWanted = 0;
        Array.Clear(_heardSyncs);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!ShouldBeHandling)
            return;
        _seesPreview = AcceptPreview.Value;
        KeepSyncGroup();
        KeepWatch();
    }

    protected override void StopHandling()
    {
        LetGoOfGroups();
        base.StopHandling();
    }

    private void LetGoOfGroups()
    {
        UdpLease? group;
        SacnDiscoveryWatch? watch;
        lock (_groupsLock)
        {
            _groupsEpoch++;
            _watchEpoch++;
            group = _syncGroup;
            _syncGroup = null;
            watch = _watch;
            _watch = null;
        }
        _syncGroupHeld = 0;
        _watchWanted = false;
        group?.Dispose();
        watch?.Dispose();
    }

    // joins the multicast group of the sync universe a source names. off the frame since joining can block, at most
    // once a second
    // the task stores what it opens where the stop will find it, a closing world drops queued work and the port must
    // not stay open
    private void KeepSyncGroup()
    {
        int wanted;
        lock (FrameLock)
            wanted = _syncGroupWanted;
        if (wanted == Universe.Value)
            wanted = 0;
        if (wanted == _syncGroupHeld || PortLease == null)
            return;
        long now = Stopwatch.GetTimestamp();
        if (_syncGroupChanged != 0 && Stopwatch.GetElapsedTime(_syncGroupChanged, now).TotalSeconds < SyncGroupChangeSeconds)
            return;
        _syncGroupChanged = now;
        _syncGroupHeld = wanted;
        UdpLease? old;
        int epoch;
        lock (_groupsLock)
        {
            old = _syncGroup;
            _syncGroup = null;
            epoch = ++_groupsEpoch;
        }
        int port = ListenPort;
        _ = Task.Run(() =>
        {
            old?.Dispose();
            if (wanted == 0)
                return;
            var lease = UdpPorts.Join(port, new Nobody(), out _);
            lease?.JoinGroup(SacnProtocol.GroupOf(wanted));
            lock (_groupsLock)
            {
                if (_groupsEpoch == epoch)
                {
                    _syncGroup = lease;
                    return;
                }
            }
            lease?.Dispose();
        });
    }

    private void KeepWatch()
    {
        bool wanted = ListenForUniverses.Value && PortLease != null;
        if (wanted == _watchWanted)
            return;
        _watchWanted = wanted;
        SacnDiscoveryWatch? old;
        int epoch;
        lock (_groupsLock)
        {
            old = _watch;
            _watch = null;
            epoch = ++_watchEpoch;
        }
        int port = ListenPort;
        _ = Task.Run(() =>
        {
            old?.Dispose();
            if (!wanted)
                return;
            var watch = SacnDiscoveryWatch.Open(port, out _);
            lock (_groupsLock)
            {
                if (_watchEpoch == epoch && _watchWanted)
                {
                    _watch = watch;
                    return;
                }
            }
            watch?.Dispose();
        });
    }

    // empty except on the handling machine, and while not listening
    public IReadOnlyList<SacnUniverseInfo> KnownUniverses()
    {
        SacnDiscoveryWatch? watch;
        lock (_groupsLock)
            watch = _watch;
        return ShouldBeHandling && watch != null ? watch.Rows() : Array.Empty<SacnUniverseInfo>();
    }

    // one shared wait for concurrent callers under the receive allow, nothing leaves this machine but a group join
    public async Task<SacnUniverseSearchResult> FindUniversesAsync(CancellationToken cancel)
    {
        if (!ShouldBeHandling)
            return SacnUniverseSearchResult.Failed("This machine is not handling this receiver");
        var target = AccessTarget.OnLocalPort(ReceiveScope, ListenPort).In(AccessWorld.Of(World));
        var answer = await Access.AskAsync(target, Asker, World.Name, AccessReason.Value, cancel).ConfigureAwait(false);
        if (answer != WebAccessAnswer.Allowed)
        {
            return SacnUniverseSearchResult.Denied(answer == WebAccessAnswer.Denied
                ? "Listening for universes was denied"
                : "Listening for universes was not answered");
        }
        return await SacnDiscoveryWatch.SearchAsync(SacnProtocol.Port, cancel).ConfigureAwait(false);
    }

    // last heard source, name, priority, preview flag. false when nothing is being heard
    public bool TryReadSource(out string name, out int priority, out bool preview, out string id, out string address)
    {
        name = string.Empty;
        priority = 0;
        preview = false;
        id = string.Empty;
        address = string.Empty;
        if (!ShouldBeHandling)
            return false;
        lock (FrameLock)
        {
            DmxSourceTable.Source? last = null;
            for (int i = 0; i < Sources.Count; i++)
            {
                var source = Sources.At(i);
                if (last == null || source.Order > last.Order)
                    last = source;
            }
            if (last == null)
                return false;
            name = last.Name;
            priority = last.Priority;
            preview = last.Preview;
            id = last.Id.ToString();
            address = last.From?.ToString() ?? string.Empty;
            return true;
        }
    }

    protected override void Take(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!SacnCodec.IsE131(datagram))
        {
            CountBad();
            return;
        }
        if (SacnCodec.IsExtended(datagram))
        {
            if (SacnCodec.TryReadSync(datagram, out int address))
                TakeSync(address);
            return;
        }
        if (!SacnCodec.TryReadData(datagram, out var data))
        {
            CountBad();
            return;
        }
        if (data.Universe != WantedUniverse || (data.IsPreview && !_seesPreview))
            return;
        // levels and per-channel priorities only, other start codes are different data in the same bytes
        bool priorities = data.StartCode == SacnProtocol.StartCodeChannelPriority;
        if (data.StartCode != 0 && !priorities && !data.IsTerminated)
            return;
        long now = Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            var source = Sources.Find(data.Source);
            if (data.IsTerminated)
            {
                if (source != null)
                {
                    source.From = from;
                    for (int i = 0; i < Sources.Count; i++)
                    {
                        if (ReferenceEquals(Sources.At(i), source))
                        {
                            DropSource(i, stopped: true);
                            break;
                        }
                    }
                }
                return;
            }
            if (source != null)
            {
                // signed 8 bit diff, 0 to -19 is out of order and anything else is a stream moving on or restarting
                int ahead = (sbyte)(data.Sequence - source.Sequence);
                if (ahead <= 0 && ahead > -LateWindow)
                {
                    NoteHeard(source, from, now);
                    return;
                }
            }
            else if ((source = Sources.Add(data.Source)) == null)
                return;
            source.Sequence = data.Sequence;
            if (source.Priority != data.Priority)
            {
                source.Priority = data.Priority;
                MarkFresh();
            }
            source.Preview = data.IsPreview;
            SacnCodec.ReadSourceName(data.SourceName, source);
            if (priorities)
            {
                source.ChannelPriorities ??= new byte[DmxRules.ChannelCount];
                Array.Clear(source.ChannelPriorities);
                for (int i = 0; i < data.Channels.Length; i++)
                    source.ChannelPriorities[i] = System.Math.Min(data.Channels[i], (byte)SacnProtocol.MaxPriority);
                source.ChannelPrioritiesHeard = now;
                NoteHeard(source, from, now);
                MarkFresh();
                return;
            }
            TakeLevels(source, data, from, now);
        }
    }

    // under FrameLock. sync is per source, the port is shared so syncs for other universes turn up too and an address
    // means nothing until a source feeding this universe names it
    // nothing is held for a sync until one arrived for that address, data naming another address or none drops what
    // was held, unsent
    private void TakeLevels(DmxSourceTable.Source source, in SacnDataPacket data, IPAddress from, long now)
    {
        if (source.SyncAddress != data.SyncAddress)
        {
            source.SyncAddress = data.SyncAddress;
            source.SyncSeen = false;
            source.ParkedLength = 0;
        }
        source.Forced = data.ForceSync;
        if (data.SyncAddress != 0 && !StillNamed(_syncGroupWanted))
            _syncGroupWanted = data.SyncAddress;
        if (data.SyncAddress != 0 && !source.SyncSeen && SyncWasHeard(data.SyncAddress, data.ForceSync, now, out long until))
        {
            source.SyncSeen = true;
            source.SyncUntil = until;
        }
        if (source.SyncSeen && (now < source.SyncUntil || !source.Forced))
        {
            source.Parked ??= new byte[DmxRules.ChannelCount];
            data.Channels.CopyTo(source.Parked);
            source.ParkedLength = System.Math.Max(source.ParkedLength, data.Channels.Length);
            NoteHeard(source, from, now);
            return;
        }
        // anything still parked is older than this
        source.ParkedLength = 0;
        Feed(source, data.Channels, from, now);
    }

    // under FrameLock. a source can start or return into a sync already running
    // a forced one follows it while it lasts, one marked not to force stays frozen however long ago the sync came
    private bool SyncWasHeard(int address, bool forced, long now, out long until)
    {
        until = 0;
        foreach (var heard in _heardSyncs)
        {
            if (heard.Address != address || heard.At == 0)
                continue;
            until = heard.At + (long)(Stopwatch.Frequency * SacnProtocol.DataLossSeconds);
            return !forced || now < until;
        }
        return false;
    }

    private void NoteSync(int address, long now)
    {
        for (int i = 0; i < _heardSyncs.Length; i++)
        {
            if (_heardSyncs[i].Address == address)
            {
                _heardSyncs[i].At = now;
                return;
            }
        }
        _heardSyncs[_nextHeardSync] = new HeardSync { Address = address, At = now };
        _nextHeardSync = (_nextHeardSync + 1) % _heardSyncs.Length;
    }

    // under FrameLock. one sync group joined at a time, the first named address keeps it while any source names it,
    // so two sources don't take turns leaving each other's group
    private bool StillNamed(int address)
    {
        if (address == 0)
            return false;
        for (int i = 0; i < Sources.Count; i++)
        {
            if (Sources.At(i).SyncAddress == address)
                return true;
        }
        return false;
    }

    private void TakeSync(int address)
    {
        long now = Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            NoteSync(address, now);
            for (int i = 0; i < Sources.Count; i++)
            {
                var source = Sources.At(i);
                if (source.SyncAddress != address)
                    continue;
                source.SyncSeen = true;
                source.SyncUntil = now + (long)(Stopwatch.Frequency * SacnProtocol.DataLossSeconds);
                ReleaseParked(source);
            }
        }
    }

    // under FrameLock. keeps its arrival time, releasing a parked frame isn't hearing it again
    private void ReleaseParked(DmxSourceTable.Source source)
    {
        if (source.ParkedLength == 0)
            return;
        Feed(source, source.Parked.AsSpan(0, source.ParkedLength), source.From!, source.Heard);
        source.ParkedLength = 0;
    }

    // sync gone quiet, a source that allows forcing carries on without it and one that doesnt stays frozen till syncs come back
    protected override void Sweep(long now)
    {
        for (int i = 0; i < Sources.Count; i++)
        {
            var source = Sources.At(i);
            if (source.SyncSeen && source.Forced && now >= source.SyncUntil)
            {
                source.SyncSeen = false;
                ReleaseParked(source);
            }
            if (source.ChannelPrioritiesHeard != 0 && Stopwatch.GetElapsedTime(source.ChannelPrioritiesHeard, now).TotalSeconds >= SacnProtocol.DataLossSeconds)
            {
                source.ChannelPrioritiesHeard = 0;
                MarkFresh();
            }
        }
    }
}
