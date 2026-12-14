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

namespace Lumora.Core.Networking.ArtNet;

// share one poller per machine and stop when the last consented watcher leaves
// discovery replies grant no permission to send to discovered devices - xlinka
internal sealed class ArtNetDiscovery : IUdpConsumer
{
    internal interface IWatcher
    {
        bool WantsDiagnostics { get; }

        int DiagnosticPriority { get; }

        // off the world thread, bounded by the caller
        void NodeFound(in ArtNetFoundNode node);

        void NodeLost(in ArtNetFoundNode node);

        void Diagnostic(string text, int priority, int logicalPort, string from);
    }

    private const double ReadAgainSeconds = 1;

    private static readonly object Lock = new();
    private static ArtNetDiscovery? _running;
    private static long _lastPoll;

    private readonly object _state = new();
    private readonly List<IWatcher> _watchers = new();
    private readonly Dictionary<(IPAddress Address, byte Bind), Entry> _nodes = new();
    private readonly CancellationTokenSource _stop = new();
    private UdpLease? _lease;
    private long _lastDiagnostic;

    private sealed class Entry
    {
        public ArtNetFoundNode Node;
        public long Heard;
    }

    // null when watching, else why not
    public static string? Watch(IWatcher watcher)
    {
        lock (Lock)
        {
            var discovery = _running;
            if (discovery == null)
            {
                discovery = new ArtNetDiscovery();
                discovery._lease = UdpPorts.Join(ArtNetProtocol.Port, discovery, out var error);
                if (discovery._lease == null)
                    return error ?? "The port could not be opened";
                _running = discovery;
                _ = Task.Run(discovery.PollLoopAsync);
            }
            lock (discovery._state)
            {
                if (discovery._watchers.Contains(watcher))
                    return null;
                discovery._watchers.Add(watcher);
                // no NodeFound fires again for known nodes, so replay them to a late watcher
                foreach (var entry in discovery._nodes.Values)
                    watcher.NodeFound(entry.Node);
            }
            return null;
        }
    }

    public static void Unwatch(IWatcher watcher)
    {
        lock (Lock)
        {
            if (_running is not { } discovery)
                return;
            lock (discovery._state)
            {
                discovery._watchers.Remove(watcher);
                if (discovery._watchers.Count > 0)
                    return;
            }
            _running = null;
            discovery._stop.Cancel();
            discovery._lease?.Dispose();
        }
    }

    public static ArtNetFoundNode[] Known()
    {
        lock (Lock)
        {
            if (_running is not { } discovery)
                return Array.Empty<ArtNetFoundNode>();
            lock (discovery._state)
                return discovery._nodes.Values.Select(entry => entry.Node).ToArray();
        }
    }

    // poll floor however the mode is switched. a search already limits itself to one per 3 s
    public static bool TryTakePoll()
    {
        long now = Stopwatch.GetTimestamp();
        lock (Lock)
        {
            if (_lastPoll != 0 && Stopwatch.GetElapsedTime(_lastPoll, now).TotalSeconds < ArtNetLimits.PollFloorSeconds)
                return false;
            _lastPoll = now;
            return true;
        }
    }

    private async Task PollLoopAsync()
    {
        var cancel = _stop.Token;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                PollOnce();
                await Task.Delay(TimeSpan.FromSeconds(ArtNetLimits.PollSeconds), cancel).ConfigureAwait(false);
                DropSilent();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void PollOnce()
    {
        if (!TryTakePoll())
            return;
        bool diagnostics = false;
        int priority = 0xFF;
        lock (_state)
        {
            foreach (var watcher in _watchers)
            {
                if (watcher.WantsDiagnostics)
                {
                    diagnostics = true;
                    priority = System.Math.Min(priority, watcher.DiagnosticPriority);
                }
            }
        }
        var poll = ArtNetCodec.WritePoll(diagnostics, diagnostics ? priority : 0);
        var lease = _lease;
        if (lease == null)
            return;
        foreach (var network in AttachedNetworks.Broadcasts())
            lease.TrySend(poll, new IPEndPoint(network, ArtNetProtocol.Port), broadcast: true);
    }

    private void DropSilent()
    {
        long now = Stopwatch.GetTimestamp();
        lock (_state)
        {
            foreach (var key in _nodes.Keys.ToList())
            {
                var entry = _nodes[key];
                if (Stopwatch.GetElapsedTime(entry.Heard, now).TotalSeconds < ArtNetLimits.NodeLostSeconds)
                    continue;
                _nodes.Remove(key);
                foreach (var watcher in _watchers)
                    watcher.NodeLost(entry.Node);
            }
        }
    }

    // port's thread. a flood of fake replies costs nothing past the cap
    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!ArtNetCodec.TryReadOpCode(datagram, out ushort opCode))
            return;
        if (opCode == ArtNetProtocol.OpDiagData)
        {
            TakeDiagnostic(datagram, from);
            return;
        }
        if (opCode != ArtNetProtocol.OpPollReply)
            return;
        // a known node is re-read once a second at most however fast it sends, a flood must not churn garbage on the
        // port's thread
        // past the cap an unknown sender costs nothing
        long now = Stopwatch.GetTimestamp();
        lock (_state)
        {
            if (datagram.Length > 211 && _nodes.TryGetValue((from, datagram[211]), out var seen) && Stopwatch.GetElapsedTime(seen.Heard, now).TotalSeconds < ReadAgainSeconds)
                return;
            if (_nodes.Count >= ArtNetLimits.MaxFoundNodes && !(datagram.Length > 211 && _nodes.ContainsKey((from, datagram[211]))))
                return;
        }
        if (!ArtNetCodec.TryReadPollReply(datagram, out var reply))
            return;
        var node = new ArtNetFoundNode(from.ToString(), reply);
        lock (_state)
        {
            if (_nodes.TryGetValue((from, reply.BindIndex), out var entry))
            {
                entry.Node = node;
                entry.Heard = now;
                return;
            }
            if (_nodes.Count >= ArtNetLimits.MaxFoundNodes)
                return;
            _nodes[(from, reply.BindIndex)] = new Entry { Node = node, Heard = now };
            foreach (var watcher in _watchers)
                watcher.NodeFound(node);
        }
    }

    private void TakeDiagnostic(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        long now = Stopwatch.GetTimestamp();
        long step = Stopwatch.Frequency / ArtNetLimits.HeardDiagnosticsPerSecond;
        lock (_state)
        {
            if (now - _lastDiagnostic < step)
                return;
            _lastDiagnostic = now;
        }
        if (!ArtNetCodec.TryReadDiagnostic(datagram, out int priority, out int port, out string text))
            return;
        lock (_state)
        {
            foreach (var watcher in _watchers)
            {
                if (watcher.WantsDiagnostics && priority >= watcher.DiagnosticPriority)
                    watcher.Diagnostic(text, priority, port, from.ToString());
            }
        }
    }
}
