// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.Sacn;

// expire silent discovery sources after two intervals and cap total storage rather than each page
// callers obtain receive consent before opening - xlinka
internal sealed class SacnDiscoveryWatch : IUdpConsumer, IDisposable
{
    private const int MaxSources = 64;
    private const int MaxPages = 8;
    private const int MaxRows = 1024;
    private const double ReadAgainSeconds = 1;

    // a read node can run every frame and pages can change as fast as they arrive, rebuild the list no more often than this
    private const double RowsFreshSeconds = 0.25;

    private static readonly object SearchLock = new();
    private static Task<SacnUniverseSearchResult>? _searching;

    private readonly object _state = new();
    private readonly Dictionary<Guid, Source> _sources = new();
    private IReadOnlyList<SacnUniverseInfo> _rows = Array.Empty<SacnUniverseInfo>();
    private long _rowsAt;
    private int _kept;
    private UdpLease? _lease;

    private sealed class Source
    {
        public readonly int[]?[] Pages = new int[]?[MaxPages];
        public readonly long[] PageRead = new long[MaxPages];
        public string Name = string.Empty;
        public string Id = string.Empty;
        public long Heard;
    }

    public static SacnDiscoveryWatch? Open(int port, out string? error)
    {
        var watch = new SacnDiscoveryWatch();
        watch._lease = UdpPorts.Join(port, watch, out error);
        if (watch._lease == null)
            return null;
        watch._lease.JoinGroup(SacnProtocol.GroupOf(SacnProtocol.DiscoveryUniverse));
        return watch;
    }

    // one interval plus a second so every compliant source has sent once. one shared wait for all callers
    public static Task<SacnUniverseSearchResult> SearchAsync(int port, CancellationToken cancel)
    {
        Task<SacnUniverseSearchResult> search;
        lock (SearchLock)
        {
            if (_searching is not { IsCompleted: false })
                _searching = Task.Run(() => RunAsync(port));
            search = _searching;
        }
        return search.WaitAsync(cancel);
    }

    private static async Task<SacnUniverseSearchResult> RunAsync(int port)
    {
        using var watch = Open(port, out var error);
        if (watch == null)
            return SacnUniverseSearchResult.Failed(error ?? "The port could not be opened");
        await Task.Delay(TimeSpan.FromSeconds(SacnProtocol.DiscoveryIntervalSeconds + 1)).ConfigureAwait(false);
        return new SacnUniverseSearchResult(WebOutcome.Response, watch.Rows(fresh: true), string.Empty);
    }

    public IReadOnlyList<SacnUniverseInfo> Rows(bool fresh = false)
    {
        long now = Stopwatch.GetTimestamp();
        lock (_state)
        {
            if (!fresh && _rowsAt != 0 && Stopwatch.GetElapsedTime(_rowsAt, now).TotalSeconds < RowsFreshSeconds)
                return _rows;
            foreach (var pair in _sources.Where(p => Stopwatch.GetElapsedTime(p.Value.Heard, now).TotalSeconds >= 2 * SacnProtocol.DiscoveryIntervalSeconds).ToList())
            {
                foreach (var page in pair.Value.Pages)
                    _kept -= page?.Length ?? 0;
                _sources.Remove(pair.Key);
            }
            var rows = new List<SacnUniverseInfo>(_kept);
            foreach (var source in _sources.Values)
            {
                foreach (var page in source.Pages)
                {
                    if (page == null)
                        continue;
                    foreach (int universe in page)
                        rows.Add(new SacnUniverseInfo(universe, source.Name, source.Id));
                }
            }
            _rows = rows.OrderBy(row => row.Universe).ThenBy(row => row.SourceId, StringComparer.Ordinal).ToList();
            _rowsAt = now;
            return _rows;
        }
    }

    // port's thread. past the caps a flood costs one decode at most
    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!SacnCodec.IsExtended(datagram) || !SacnCodec.TryReadDiscovery(datagram, out var packet) || packet.Page >= MaxPages)
            return;
        long now = Stopwatch.GetTimestamp();
        lock (_state)
        {
            if (!_sources.TryGetValue(packet.Source, out var source))
            {
                if (_sources.Count >= MaxSources)
                    return;
                source = new Source { Id = packet.Source.ToString(), Name = SacnCodec.ReadName(packet.SourceName) };
                _sources[packet.Source] = source;
            }
            source.Heard = now;
            // sources send this every 10 s, past once a second per page it costs only this check
            if (source.PageRead[packet.Page] != 0 && Stopwatch.GetElapsedTime(source.PageRead[packet.Page], now).TotalSeconds < ReadAgainSeconds)
                return;
            source.PageRead[packet.Page] = now;
            _kept -= source.Pages[packet.Page]?.Length ?? 0;
            source.Pages[packet.Page] = null;
            int count = System.Math.Min(packet.Universes.Length / 2, MaxRows - _kept);
            var universes = new List<int>(System.Math.Max(count, 0));
            for (int i = 0; i < count; i++)
            {
                int universe = SacnCodec.UniverseAt(packet.Universes, i);
                if (SacnProtocol.IsUniverse(universe))
                    universes.Add(universe);
            }
            source.Pages[packet.Page] = universes.ToArray();
            _kept += universes.Count;
            // a shorter list clears its old pages
            for (int i = packet.LastPage + 1; i < MaxPages; i++)
            {
                _kept -= source.Pages[i]?.Length ?? 0;
                source.Pages[i] = null;
            }
        }
    }

    public void Dispose()
    {
        _lease?.Dispose();
        _lease = null;
    }
}
