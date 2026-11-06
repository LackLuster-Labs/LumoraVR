// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Lumora.Core.Networking.Udp;

// callers obtain WebAccess consent before opening; send in posted order off the world thread
// broadcast requires opt-in; local-port bindings are exclusive and use loopback for loopback targets
// reject sends exceeding queue or machine budgets - xlinka
public sealed class UdpSender : IDisposable
{
    private static readonly UdpBudget Budget = new(UdpLimits.SendPacketsPerSecond, UdpLimits.SendBytesPerSecond);

    // a datagram, or a marker that completes once everything ahead of it has left
    private readonly record struct Outgoing(byte[]? Datagram, TaskCompletionSource? Done);

    private static int _open;

    private readonly Socket _socket;
    private readonly IPEndPoint _target;
    private readonly Channel<Outgoing> _queue;
    private int _disposed;
    private long _sent;
    private string? _lastError;

    public bool IsOpen => Volatile.Read(ref _disposed) == 0;

    // datagrams actually sent from the socket
    public long Sent => Interlocked.Read(ref _sent);

    // last send the system refused, empty once one succeeds
    public string LastError => Volatile.Read(ref _lastError) ?? string.Empty;

    internal static int OpenCount => Volatile.Read(ref _open);

    internal static bool TakeBudget(int bytes) => Budget.TryTake(bytes);

    private UdpSender(Socket socket, IPEndPoint target)
    {
        _socket = socket;
        _target = target;
        // TryWrite only so nothing waits. a full queue returns false, the dropping modes would return true
        _queue = Channel.CreateBounded<Outgoing>(new BoundedChannelOptions(UdpLimits.MaxQueuedSends)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        _ = Task.Run(PumpAsync);
    }

    // null plus reason when it can't open, never throws
    public static UdpSender? Open(IPEndPoint target, int localPort, bool allowBroadcast, out string? error)
    {
        error = null;
        if (Interlocked.Increment(ref _open) > UdpLimits.MaxSenders)
        {
            Interlocked.Decrement(ref _open);
            error = $"Too many senders are open on this machine (limit {UdpLimits.MaxSenders})";
            return null;
        }
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.EnableBroadcast = allowBroadcast;
            // TTL 1 so multicast from here stays on the local network whatever a router would do
            if (target.Address.GetAddressBytes() is { Length: 4 } bytes && bytes[0] is >= 224 and <= 239)
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
            if (localPort != 0)
            {
                UdpPorts.MakeExclusive(socket);
                socket.Bind(new IPEndPoint(IPAddress.IsLoopback(target.Address) ? IPAddress.Loopback : IPAddress.Any, localPort));
            }
            return new UdpSender(socket, target);
        }
        catch (Exception ex)
        {
            socket.Dispose();
            Interlocked.Decrement(ref _open);
            error = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                ? $"Port {localPort} is in use by another program"
                : $"Could not open a socket from port {localPort}";
            return null;
        }
    }

    // false when not taken = closed, too big, queue full or over budget
    public bool TrySend(byte[] datagram)
    {
        if (!IsOpen || datagram.Length > UdpLimits.MaxDatagramBytes || !Budget.TryTake(datagram.Length))
            return false;
        return _queue.Writer.TryWrite(new Outgoing(datagram, null));
    }

    // completes once everything posted before it has left or failed
    public Task WhenSent()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!IsOpen || !_queue.Writer.TryWrite(new Outgoing(null, done)))
            done.TrySetResult();
        return done.Task;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _queue.Writer.TryComplete();
    }

    // drains the queue before closing so the last values of a sender turning off still arrive
    private async Task PumpAsync()
    {
        try
        {
            await foreach (var outgoing in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (outgoing.Datagram is not { } datagram)
                {
                    outgoing.Done?.TrySetResult();
                    continue;
                }
                try
                {
                    await _socket.SendToAsync(datagram, SocketFlags.None, _target).ConfigureAwait(false);
                    Interlocked.Increment(ref _sent);
                    Volatile.Write(ref _lastError, null);
                }
                catch (SocketException ex)
                {
                    Volatile.Write(ref _lastError, $"The send failed ({ex.SocketErrorCode})");
                }
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException)
        {
        }
        finally
        {
            while (_queue.Reader.TryRead(out var left))
                left.Done?.TrySetResult();
            _socket.Dispose();
            Interlocked.Decrement(ref _open);
        }
    }
}
