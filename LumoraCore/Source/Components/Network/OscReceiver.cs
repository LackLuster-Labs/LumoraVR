// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Osc;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Network;

// keep the latest value per subscribed path and argument while event messages use a separate bounded queue
// bound the remembered-path table and retain graph-requested paths - xlinka
[ComponentCategory("Network/OSC")]
public sealed class OscReceiver : OscHandler, IUdpConsumer
{
    public const int MaxPendingValues = 4096;
    public const int MaxQueuedMessages = 256;
    public const int MaxMessagesPerFrame = 64;
    public const int MaxHeardPaths = 4096;
    public const int MaxAskedPaths = 256;

    // max message size kept for an unrequested path, 4096 paths at nearly 64 KB each would be 256 MB
    public const int MaxHeardSize = 2048;

    public readonly Sync<int> Port = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<bool> IsListening = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> ConnectionError = new();

    // world thread, arrival order
    public event Action<OscMessage>? MessageArrived;

    private readonly LatestByKey<(string Path, int Index), OscArgument> _latest = new(MaxPendingValues);
    private readonly ConcurrentQueue<OscMessage> _messages = new();
    private readonly LatestByKey<string, OscMessage> _arrived = new(MaxPendingValues);

    // world thread only
    private readonly Dictionary<string, OscMessage> _heard = new(StringComparer.Ordinal);
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);
    private volatile HashSet<string> _wanted = new();
    private volatile bool _wantsMessages;
    private int _queuedMessages;
    private CancellationTokenSource? _stop;
    private UdpLease? _lease;
    private string? _error;
    private int _port;
    private bool _handling;
    private AccessTarget[]? _allowances;

    // datagrams that weren't valid OSC
    private long _badPackets;

    public long BadPackets => Interlocked.Read(ref _badPackets);

    protected override bool IsConfigurationValid => Port.Value is >= 1 and <= AccessTarget.MaxPort;

    protected override bool IsHandling => _handling;

    protected override IReadOnlyList<AccessTarget>? Allowances => _allowances;

    protected override void StartHandling()
    {
        _handling = true;
        _port = Port.Value;
        _error = null;
        ForgetHeard();
        SetStatus(ConnectionError, string.Empty);
        var stop = new CancellationTokenSource();
        _stop = stop;
        int port = _port;
        var target = AccessTarget.OnLocalPort(AccessScope.OscReceive, port).In(AccessWorld.Of(World));
        _allowances = new[] { target };
        NoteAsking();
        Access.AskAsync(target, Asker, World.Name, AccessReason.Value, stop.Token)
            .ContinueWith(done => Answered(done, port, stop), TaskScheduler.Default);
    }

    private void Answered(Task<WebAccessAnswer> done, int port, CancellationTokenSource stop)
    {
        if (stop.IsCancellationRequested || !done.IsCompletedSuccessfully)
            return;
        UdpLease? lease = null;
        string? error;
        switch (done.Result)
        {
            case WebAccessAnswer.Allowed:
                lease = UdpPorts.Join(port, this, out error);
                break;
            case WebAccessAnswer.Denied:
                error = $"Listening on port {port} was denied";
                break;
            default:
                error = $"Listening on port {port} was not answered";
                break;
        }
        var world = World;
        if (world == null || world.IsDisposed)
        {
            lease?.Dispose();
            return;
        }
        world.RunSynchronously(() =>
        {
            if (stop.IsCancellationRequested || IsDestroyed)
            {
                lease?.Dispose();
                return;
            }
            _lease = lease;
            _error = error;
            NoteAnswered(lease != null);
        });
    }

    protected override void UpdateConfiguration()
    {
        if (_port == Port.Value)
            return;
        StopHandling();
        StartHandling();
    }

    protected override void StopHandling()
    {
        _handling = false;
        _stop?.Cancel();
        _stop = null;
        _lease?.Dispose();
        _lease = null;
        _error = null;
        ForgetHeard();
        _messages.Clear();
        Interlocked.Exchange(ref _queuedMessages, 0);
        SetStatus(IsListening, false);
        SetStatus(ConnectionError, string.Empty);
    }

    private void ForgetHeard()
    {
        _latest.Clear();
        _arrived.Clear();
        _heard.Clear();
        _asked.Clear();
    }

    protected override void ClearStatus()
    {
        SetStatus(IsListening, false);
        SetStatus(ConnectionError, string.Empty);
    }

    // last message at exactly this path since the port opened. null until one arrives, and on every machine but the
    // handling user's. world thread
    public OscMessage? LastAt(string? path)
    {
        if (!_handling || path == null)
            return null;
        if (_heard.TryGetValue(path, out var message))
            return message;
        if (_asked.Count < MaxAskedPaths && OscAddress.IsValid(path))
            _asked.Add(path);
        return null;
    }

    protected override void ValuesChanged()
    {
        var wanted = new HashSet<string>(Values.Keys, StringComparer.Ordinal);
        _wanted = wanted;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _wantsMessages = MessageArrived != null;
        if (!ShouldBeHandling)
            return;

        bool listening = _lease is { IsListening: true };
        SetStatus(IsListening, listening);
        if (!listening)
            SetStatus(ConnectionError, _error ?? string.Empty);

        foreach (var pair in _latest.Take())
        {
            if (!Values.TryGetValue(pair.Key.Path, out var slots) || !slots.TryGetValue(pair.Key.Index, out var holders))
                continue;
            foreach (var holder in holders)
                holder.Receive(pair.Value);
        }

        foreach (var pair in _arrived.Take())
        {
            if (_asked.Contains(pair.Key) || (IsSmall(pair.Value) && (_heard.Count < MaxHeardPaths || _heard.ContainsKey(pair.Key))))
                _heard[pair.Key] = pair.Value;
            else
                _heard.Remove(pair.Key);
        }

        for (int i = 0; i < MaxMessagesPerFrame && _messages.TryDequeue(out var message); i++)
        {
            Interlocked.Decrement(ref _queuedMessages);
            MessageArrived?.Invoke(message);
        }
    }

    private static bool IsSmall(OscMessage message)
    {
        int size = message.Address.Length;
        var arguments = message.Arguments;
        for (int i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            size += 8 + (argument.AsString?.Length ?? 0) + (argument.AsBlob?.Length ?? 0);
        }
        return size <= MaxHeardSize;
    }

    // port thread
    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!OscPacket.TryRead(datagram, out var packet))
        {
            Interlocked.Increment(ref _badPackets);
            return;
        }
        Take(packet!);
    }

    private void Take(OscPacket packet)
    {
        if (packet is OscBundle bundle)
        {
            foreach (var element in bundle.Elements)
                Take(element);
            return;
        }
        var message = (OscMessage)packet;
        _arrived.Put(message.Address, message);
        if (_wanted.Contains(message.Address))
        {
            var arguments = message.Arguments;
            for (int i = 0; i < arguments.Count; i++)
                _latest.Put((message.Address, i), arguments[i]);
        }
        if (_wantsMessages && Volatile.Read(ref _queuedMessages) < MaxQueuedMessages)
        {
            Interlocked.Increment(ref _queuedMessages);
            _messages.Enqueue(message);
        }
    }
}
