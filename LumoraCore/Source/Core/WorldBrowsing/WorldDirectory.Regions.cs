// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Transport.LNL;

namespace Lumora.Core.WorldBrowsing;

// regions are the relay nodes' regions. a session names the region of the node holding it, the round trip shown
// is to this machine's nearest node of that region -xlinka
public static partial class WorldDirectory
{
    private static int _measuring;
    private static long _measuredAt = -100_000;
    private const long MeasureGapMs = 30_000;

    public static IReadOnlyList<RegionInfo> Regions()
    {
        var nodes = NatNodes();
        if (nodes.Count == 0)
        {
            MeasureRegions();
            return Array.Empty<RegionInfo>();
        }
        var regions = new List<RegionInfo>();
        foreach (var group in nodes.GroupBy(n => string.IsNullOrWhiteSpace(n.Region) ? n.Name : n.Region.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var best = group.OrderBy(n => NetworkNodeDirectory.LastPing(n) ?? double.MaxValue).ThenByDescending(n => n.HasCapacity).First();
            regions.Add(new RegionInfo(group.Key, best.Id, best.Name, Ms(NetworkNodeDirectory.LastPing(best)), group.Any(n => n.HasCapacity)));
        }
        if (regions.Any(r => r.PingMs == null))
            MeasureRegions();
        regions.Sort(static (a, b) => (a.PingMs ?? int.MaxValue) != (b.PingMs ?? int.MaxValue)
            ? (a.PingMs ?? int.MaxValue).CompareTo(b.PingMs ?? int.MaxValue) : string.Compare(a.Region, b.Region, StringComparison.OrdinalIgnoreCase));
        return regions;
    }

    public static RegionInfo? NearestRegion() => Regions().FirstOrDefault(r => r.HasRoom && r.PingMs != null);

    public static int? PingTo(string? region)
    {
        if (string.IsNullOrWhiteSpace(region))
            return null;
        double? best = null;
        foreach (var node in NetworkNodeDirectory.Cached)
        {
            if (node.Kind != NetworkNodeDirectory.KindNat || !string.Equals(node.Region?.Trim(), region.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;
            if (NetworkNodeDirectory.LastPing(node) is { } ms && (best == null || ms < best))
                best = ms;
        }
        return Ms(best);
    }

    // at most every 30 s, Revision moves when the answers are in
    public static void MeasureRegions()
    {
        long now = Clock.ElapsedMilliseconds;
        if (now - Interlocked.Read(ref _measuredAt) < MeasureGapMs || Interlocked.Exchange(ref _measuring, 1) == 1)
            return;
        Interlocked.Exchange(ref _measuredAt, now);
        _ = Task.Run(async () =>
        {
            try
            {
                await NetworkNodeDirectory.GetAsync().ConfigureAwait(false);
                await LNLNodeProbe.PingAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"WorldDirectory: measuring regions failed - {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _measuring, 0);
                lock (SnapshotGate)
                    _snapshotAt = -100_000;
                Bump();
            }
        });
    }

    private static List<NetworkNode> NatNodes()
        => NetworkNodeDirectory.Cached.Where(n => n.Kind == NetworkNodeDirectory.KindNat && n.ProtocolVersion == NetworkNodeDirectory.ProtocolVersion).ToList();

    private static int? Ms(double? value) => value is { } ms ? (int)System.Math.Round(ms) : null;
}
