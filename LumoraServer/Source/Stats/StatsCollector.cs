// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Nexus.Transport.LNL;
using Lumora.Server.Host;
using Lumora.Server.Identity;
using Lumora.Server.Logging;

namespace Lumora.Server.Stats;

// main thread, once a second: one immutable snapshot of everything the console shows, swapped in whole. per frame it
// only keeps a running average of the frame's own work - xlinka
public sealed class StatsCollector
{
    private const int TopComponents = 12;

    private readonly ServerHost _host;
    private readonly IHostKeySession _key;
    private readonly LogGate _gate;
    private readonly Func<double> _clock;
    private readonly string _version;
    private readonly ProcessReadings _process = new();
    private readonly List<UpdateManager.ProfileEntry> _byType = new();
    private readonly List<UpdateManager.ProfileEntry> _bySlot = new();
    private readonly Dictionary<int, (World World, ulong In, ulong Out, long Streams, long Deltas, double At)> _last = new();
    private ServerStats _latest = ServerStats.Empty;
    private double _nextAt;
    private double _frameMs;
    private long _frames;
    private long _framesAtLast;
    private double _lastAt;
    private int _shape;

    public StatsCollector(ServerHost host, IHostKeySession key, LogGate gate, Func<double> clock, string version)
    {
        _host = host;
        _key = key;
        _gate = gate;
        _clock = clock;
        _version = version;
    }

    // any thread - xlinka
    public ServerStats Latest => Volatile.Read(ref _latest);

    // main thread, every frame - xlinka
    public void Frame(double workMs)
    {
        _frames++;
        if (double.IsFinite(workMs) && workMs >= 0)
            _frameMs = _frameMs <= 0 ? workMs : _frameMs * 0.95 + workMs * 0.05;
        double now = _clock();
        // a world that just started or closed shows at once, status right after the ready line agrees with it - xlinka
        int shape = Shape();
        if (now < _nextAt && shape == _shape)
            return;
        _shape = shape;
        _nextAt = now + 1;
        try
        {
            Volatile.Write(ref _latest, Build(now));
        }
        catch (Exception ex)
        {
            _gate.Offer(ServerLogLevel.Debug, LogCategories.Server, $"stats skipped a second: {ex.Message}");
        }
    }

    private int Shape()
    {
        int shape = 17;
        foreach (var slot in _host.Worlds)
            shape = shape * 31 + slot.Number * 64 + (int)slot.State * 8 + (int)(slot.Handle?.Phase ?? 0);
        return shape;
    }

    private ServerStats Build(double now)
    {
        double seconds = _lastAt > 0 ? now - _lastAt : 0;
        // a rebuild a moment after the last one keeps the rates it had, a few frames make a poor average - xlinka
        double ticks = _latest.TicksPerSecond;
        if (seconds <= 0 || seconds >= 0.5)
        {
            _process.Sample();
            ticks = seconds > 0 ? (_frames - _framesAtLast) / seconds : 0;
            _framesAtLast = _frames;
            _lastAt = now;
        }

        var engine = Engine.Current;
        var worlds = new List<WorldStats>();
        string? relay = null;
        int relayMs = -1;
        var live = new HashSet<int>();
        foreach (var slot in _host.Worlds)
        {
            var stats = World(slot, now, ref relay, ref relayMs);
            worlds.Add(stats);
            live.Add(slot.Number);
        }
        var stale = new List<int>();
        foreach (var number in _last.Keys)
        {
            if (!live.Contains(number))
                stale.Add(number);
        }
        foreach (var number in stale)
            _last.Remove(number);

        return new ServerStats
        {
            Time = DateTime.Now,
            Uptime = TimeSpan.FromSeconds(System.Math.Max(0, now - _host.StartedAt)),
            ServerName = _host.Config.Server.Name,
            Version = _version,
            KeyLabel = _key.Label,
            RelayNode = relay,
            RelayMs = relayMs,
            CpuPercent = _process.CpuPercent,
            RamUsedBytes = _process.MemoryUsed,
            RamTotalBytes = _process.MemoryTotal,
            GcHeapBytes = GC.GetTotalMemory(false),
            GcMsPerMinute = _process.GcMsPerMinute,
            FrameMs = _frameMs,
            TickRate = _host.Config.Server.TickRate,
            TicksPerSecond = ticks,
            LogSuppressed = _gate.Suppressed,
            CloudTransfers = TransferRegistry.ActiveCount,
            PixelPoolBytes = PixelBuffers.Stats.KeptBytes,
            ContentCacheBytes = engine?.ContentCache?.UsedBytes ?? 0,
            Worlds = worlds,
        };
    }

    private WorldStats World(HostedWorld slot, double now, ref string? relay, ref int relayMs)
    {
        var entry = slot.Entry;
        var stats = new WorldStats
        {
            Number = slot.Number,
            Name = slot.Name,
            State = ServerHost.Word(slot.State) + (slot.State == SlotState.Closed && slot.Note != null && slot.Note != "closed" ? $" ({slot.Note})" : string.Empty),
            Access = entry.Access.ToString(),
            Mode = entry.Mode?.ToString() ?? "-",
            MaxUsers = entry.MaxUsers,
            Port = entry.Port ?? 0,
            SavedAt = slot.LastSavedUtc?.ToLocalTime(),
            RunningSince = slot.RunningSinceUtc?.ToLocalTime(),
        };
        if (slot.Handle is not CoreWorldHandle handle || handle.World is not { } world || world.IsDestroyed || !slot.IsUp)
            return stats;

        var settings = world.Configuration;
        var session = world.Session;
        var metrics = world.Metrics;
        stats = stats with
        {
            Name = string.IsNullOrWhiteSpace(settings?.SessionName.Value) ? slot.Name : settings!.SessionName.Value,
            Access = settings != null ? WorldAccess.Word(settings.AccessLevel.Value) : stats.Access,
            Mode = world.Mode.ToString(),
            Users = handle.People,
            MaxUsers = settings?.MaxUsers.Value ?? entry.MaxUsers,
            Hidden = settings?.HideFromSessionLists.Value ?? false,
            FrameMs = metrics.AverageUpdateTimeMs,
            Components = metrics.ComponentCount,
            Slots = metrics.SlotCount,
            SessionId = session?.SessionId ?? string.Empty,
            Listed = session?.IsListed == true,
            Heaviest = Heaviest(world),
            People = People(world, handle),
        };
        if (session == null || session.IsDisposed)
            return stats;
        // a world with no port in its config shows the one it got - xlinka
        if (stats.Port == 0 && session.Connections.StartedListeners.OfType<LNLListener>().FirstOrDefault()?.LocalUri is { } local)
            stats = stats with { Port = local.Port };

        if (session.NatListener is LNLListener nat && nat.NatNode is { } node && relay == null)
        {
            relay = string.IsNullOrWhiteSpace(node.Name) ? node.Id : node.Name;
            relayMs = nat.NatRoundTripMs >= 0 ? (int)System.Math.Round(nat.NatRoundTripMs) : -1;
        }
        var connections = session.Connections;
        var (received, sent) = connections.TrafficTotals();
        var sync = session.Sync;
        long streams = sync?.TotalSentStreams ?? 0, deltas = sync?.TotalSentDeltas ?? 0;
        double inRate = 0, outRate = 0, streamRate = 0, deltaRate = 0;
        if (_last.TryGetValue(slot.Number, out var last) && ReferenceEquals(last.World, world) && now > last.At)
        {
            double span = now - last.At;
            inRate = received >= last.In ? (received - last.In) / span : 0;
            outRate = sent >= last.Out ? (sent - last.Out) / span : 0;
            streamRate = streams >= last.Streams ? (streams - last.Streams) / span : 0;
            deltaRate = deltas >= last.Deltas ? (deltas - last.Deltas) / span : 0;
        }
        _last[slot.Number] = (world, received, sent, streams, deltas, now);

        int direct = 0, relayed = 0;
        foreach (var connection in connections.GetAllConnections())
        {
            if (connection == null)
                continue;
            if (connection.ViaRelay)
                relayed++;
            else
                direct++;
        }
        float loss = 0;
        int counted = 0;
        foreach (var person in stats.People)
        {
            loss += person.LossPercent;
            counted++;
        }
        var assets = session.AssetTransferer;
        return stats with
        {
            InBytes = received,
            OutBytes = sent,
            InBytesPerSecond = inRate,
            OutBytesPerSecond = outRate,
            Network = new NetworkStats(direct, relayed, counted > 0 ? loss / counted : 0f, streamRate, deltaRate,
                assets?.DownloadJobCount ?? 0, assets?.UploadJobCount ?? 0),
        };
    }

    private List<ComponentCost> Heaviest(World world)
    {
        var costs = new List<ComponentCost>();
        var updates = world.UpdateManager;
        if (updates == null || !UpdateManager.ProfilingEnabled)
            return costs;
        _byType.Clear();
        _bySlot.Clear();
        updates.CollectProfile(_byType, _bySlot);
        _byType.Sort((a, b) => b.Ms.CompareTo(a.Ms));
        for (int i = 0; i < _byType.Count && i < TopComponents; i++)
            costs.Add(new ComponentCost(_byType[i].Name, _byType[i].Ms, _byType[i].Count));
        return costs;
    }

    private static List<UserStats> People(World world, CoreWorldHandle handle)
    {
        var people = new List<UserStats>();
        var gate = world.DataModelPermissions;
        var session = world.Session;
        var relayedUsers = new HashSet<User>();
        if (session != null && !session.IsDisposed)
        {
            foreach (var connection in session.Connections.GetAllConnections())
            {
                if (connection != null && connection.ViaRelay && session.Connections.TryGetUser(connection, out var user) && user != null)
                    relayedUsers.Add(user);
            }
        }
        foreach (var user in world.GetAllUsers())
        {
            if (user == null || user.IsDestroyed || user.IsHost)
                continue;
            people.Add(new UserStats(user.UserName.Value ?? "?", user.AccountId.Value ?? string.Empty, gate?.GetRole(user)?.Name ?? "?",
                user.Ping.Value, relayedUsers.Contains(user), handle.Joined.TryGetValue(user, out var at) ? at.ToLocalTime() : DateTime.Now,
                user.PacketLoss.Value * 100f, user.IsPresent.Value, user.IsSilenced.Value));
        }
        return people;
    }
}
