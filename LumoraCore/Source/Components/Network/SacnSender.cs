// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Sacn;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Network;

// multicast consent covers the network and permits discovery announcements
// unicast consent covers one device and must not enable discovery - xlinka
[ComponentCategory("Network/sACN")]
public sealed class SacnSender : DmxSender
{
    // 0 to 200, receivers follow the highest on a universe
    public readonly Sync<int> Priority = new(SacnProtocol.DefaultPriority);

    // marks data not for live output, receivers ignore it unless they opt in
    public readonly Sync<bool> Preview = new();

    // source name shown on desks, blank for the default, truncated to fit
    public readonly Sync<string> SourceName = new();

    // sync universe, 1 to 63999. held data names it so receivers know what to wait for
    // unset or out of range while held means this senders own universe
    public readonly Sync<int> SyncUniverse = new();

    private const float ChannelPrioritiesPerSecond = 2f;

    // throttles discovery re-announces when a world keeps changing what it carries
    private const double DiscoveryChangeSeconds = 1;

    // sACN CID, new every run, nothing tied to the user or machine
    private readonly Guid _cid = Guid.NewGuid();

    private readonly byte[] _channelPriorities = new byte[DmxRules.ChannelCount];
    private bool _hasChannelPriorities;
    private bool _channelPrioritiesDirty;
    private long _channelPrioritiesSent;
    private long _discoverySent;
    private bool _discoverySentAny;
    private int _lastDiscovered;
    private byte _syncSequence;

    protected override int FirstUniverse => SacnProtocol.MinUniverse;

    protected override int LastUniverse => SacnProtocol.MaxUniverse;

    protected override int RepeatsAfterChange => 2;

    private byte ClampedPriority => (byte)System.Math.Clamp(Priority.Value, 0, SacnProtocol.MaxPriority);

    private int ActiveSyncUniverse => SacnProtocol.IsUniverse(SyncUniverse.Value) ? SyncUniverse.Value : Universe.Value;

    protected override int SyncGroup => ActiveSyncUniverse;

    protected override bool TryRoute(string? address, int universe, out DmxRoute route, out string problem)
    {
        route = default;
        problem = string.Empty;
        if (string.IsNullOrEmpty(address))
        {
            if (!SacnProtocol.IsUniverse(universe))
            {
                problem = $"Universe {universe} is not one of {FirstUniverse} to {LastUniverse}";
                return false;
            }
            var group = SacnProtocol.GroupOf(universe);
            route = new DmxRoute(new IPEndPoint(group, SacnProtocol.Port), AccessTarget.OnLocalNetwork(AccessScope.SacnMulticast, SacnProtocol.Port),
                $"the network on universe {universe}", NumberOf(group));
            return true;
        }
        if (!TryParseDevice(address, out var device, out problem))
            return false;
        var to = new IPEndPoint(device, SacnProtocol.Port);
        route = new DmxRoute(to, AccessTarget.ToHost(AccessScope.SacnSend, address, SacnProtocol.Port), to.ToString(), NumberOf(device));
        return true;
    }

    private int SyncAddressNow => HoldForSync.Value ? ActiveSyncUniverse : 0;

    private byte[] Data(byte sequence, int universe, ReadOnlySpan<byte> channels, bool terminated, byte startCode = 0)
        => SacnCodec.WriteData(_cid, ClampedPriority, sequence, universe, channels, terminated, SourceName.Value, Preview.Value, SyncAddressNow, startCode);

    protected override byte[] BuildFrame(byte sequence, int universe, ReadOnlySpan<byte> channels) => Data(sequence, universe, channels, false);

    protected override byte[]? BuildGoodbye(byte sequence, int universe, ReadOnlySpan<byte> channels) => Data(sequence, universe, channels, true);

    protected override byte NextSequence(byte sequence) => (byte)(sequence + 1);

    // sync goes on the sync universe's group, the only one the standard allows, or straight to the device when there is one
    protected override bool TrySyncRoute(out SyncRoute route, out string problem)
    {
        route = default;
        int universe = ActiveSyncUniverse;
        if (!TryRoute(RunningTarget, universe, out var data, out problem))
            return false;
        route = new SyncRoute(data.To, null, false, data.Shown, data.PaceKey);
        return true;
    }

    protected override byte[] BuildSync() => SacnCodec.WriteSync(_cid, ++_syncSequence, ActiveSyncUniverse);

    // per-channel priority 0 to 200, sent as start code 0xDD a bit under once a second. 0 leaves that channel to others
    public string? SetChannelPriorities(int startChannel, ReadOnlySpan<byte> priorities)
    {
        if (RefusalToSearch is { } why)
            return why;
        if (!DmxRules.IsRun(startChannel, priorities.Length) || priorities.Length == 0)
            return $"{priorities.Length} priorities from {startChannel} do not fit in 1 to {DmxRules.ChannelCount}";
        for (int i = 0; i < priorities.Length; i++)
            _channelPriorities[startChannel - 1 + i] = System.Math.Min(priorities[i], (byte)SacnProtocol.MaxPriority);
        _hasChannelPriorities = true;
        _channelPrioritiesDirty = true;
        return null;
    }

    protected override void Pumped(long now)
    {
        if (_hasChannelPriorities && RanSomething && (_channelPrioritiesDirty || Elapsed(_channelPrioritiesSent, now) >= DmxRules.KeepAliveSeconds)
            && DmxPace.TryTake(PaceKey, DmxPace.ChannelPriorityLane(RunningUniverse), ChannelPrioritiesPerSecond))
        {
            if (PostToTarget(Data(TakeSequence(), RunningUniverse, _channelPriorities, false, SacnProtocol.StartCodeChannelPriority)))
            {
                _channelPrioritiesDirty = false;
                _channelPrioritiesSent = now;
            }
        }
        if (!string.IsNullOrEmpty(RunningTarget) || !RanSomething)
            return;
        // announce now, again on a change, once within the interval as the standard allows, then every 10 s
        int carrying = SyncAddressNow;
        bool changed = _discoverySentAny && carrying != _lastDiscovered;
        if (_discoverySentAny && Elapsed(_discoverySent, now) < (changed ? DiscoveryChangeSeconds : SacnProtocol.DiscoveryIntervalSeconds))
            return;
        // paced across this sender's restarts and across senders on one universe
        if (!DmxPace.TryTake(PaceKey, DmxPace.DiscoveryLane, DmxRules.DiscoveriesPerSecond))
            return;
        _lastDiscovered = carrying;
        _discoverySentAny = true;
        _discoverySent = now;
        int[] universes = carrying != 0 && carrying != RunningUniverse ? new[] { RunningUniverse, carrying } : new[] { RunningUniverse };
        Array.Sort(universes);
        var group = SacnProtocol.GroupOf(SacnProtocol.DiscoveryUniverse);
        // socket per datagram, one every 10 s. kept open, 32 universes would use up what the machine allows
        using var socket = UdpSender.Open(new IPEndPoint(group, SacnProtocol.Port), 0, allowBroadcast: false, out _);
        socket?.TrySend(SacnCodec.WriteDiscovery(_cid, SourceName.Value, 0, 0, universes));
    }

    private static double Elapsed(long since, long now) => since == 0 ? double.MaxValue : System.Diagnostics.Stopwatch.GetElapsedTime(since, now).TotalSeconds;

    protected override void Stopping(bool takenBack)
    {
        _discoverySentAny = false;
        _channelPrioritiesSent = 0;
    }
}
