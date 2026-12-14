// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Threading;

namespace Lumora.Core.Networking.Udp;

// one consumer's hold on a listening port, the last dispose closes the port
public sealed class UdpLease : IDisposable
{
    private UdpPortListener? _listener;
    private readonly IUdpConsumer _consumer;
    private IPAddress? _group;

    public int Port { get; }

    internal UdpLease(UdpPortListener listener, IUdpConsumer consumer)
    {
        _listener = listener;
        _consumer = consumer;
        Port = listener.Port;
    }

    public bool IsListening => Volatile.Read(ref _listener) is { IsListening: true };

    // sends from the listening port itself, for protocols that reply from it. blocks briefly, keep it off the frame
    public bool TrySend(byte[] datagram, IPEndPoint to, bool broadcast = false)
        => Volatile.Read(ref _listener) is { } listener && listener.TrySend(datagram, to, broadcast);

    // one multicast group per lease at most, left with the lease. false when no interface joins, unicast to this
    // machine still arrives
    public bool JoinGroup(IPAddress group)
    {
        if (Volatile.Read(ref _listener) is not { } listener || _group != null)
            return false;
        _group = group;
        return listener.JoinGroup(group);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _listener, null) is not { } listener)
            return;
        if (_group != null)
            listener.LeaveGroup(_group);
        UdpPorts.Leave(listener, _consumer);
    }
}
