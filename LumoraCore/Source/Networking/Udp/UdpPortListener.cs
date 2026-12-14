// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Lumora.Core.Networking.Web;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Udp;

// one bound socket read on its own low priority thread so a flood never reaches the frame
// public-address datagrams are dropped, the port is for this machine and its local network
internal sealed class UdpPortListener
{
    private readonly Socket _socket;
    private readonly UdpBudget _budget = new(UdpLimits.ReceivePacketsPerSecond, UdpLimits.ReceiveBytesPerSecond);
    private readonly object _sendLock = new();
    private readonly Dictionary<IPAddress, int> _groups = new();
    private volatile IUdpConsumer[] _consumers = Array.Empty<IUdpConsumer>();
    private volatile bool _closed;
    private long _dropped;

    public int Port { get; }

    public int ConsumerCount => _consumers.Length;

    public bool IsListening => !_closed;

    public long Dropped => Interlocked.Read(ref _dropped);

    public UdpPortListener(int port, IPAddress bind)
    {
        Port = port;
        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            UdpPorts.MakeExclusive(_socket);
            _socket.Bind(new IPEndPoint(bind, port));
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
        var thread = new Thread(Read)
        {
            Name = $"UDP {port}",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
        };
        thread.Start();
    }

    public void Add(IUdpConsumer consumer) => _consumers = _consumers.Append(consumer).ToArray();

    // removes one at a time, a consumer briefly holds two leases when a stop and a start cross and each disposes on its own
    public void Remove(IUdpConsumer consumer)
    {
        var consumers = _consumers.ToList();
        int at = consumers.FindIndex(c => ReferenceEquals(c, consumer));
        if (at >= 0)
            consumers.RemoveAt(at);
        _consumers = consumers.ToArray();
    }

    // broadcast is on for this one send only, so a reply never turns into a broadcast. counts against the
    // machine-wide send budget
    public bool TrySend(byte[] datagram, IPEndPoint to, bool broadcast)
    {
        if (_closed || !UdpSender.TakeBudget(datagram.Length))
            return false;
        try
        {
            lock (_sendLock)
            {
                _socket.EnableBroadcast = broadcast;
                _socket.SendTo(datagram, to);
                if (broadcast)
                    _socket.EnableBroadcast = false;
            }
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return false;
        }
    }

    // joins on every interface so a desk on any local network gets through. interfaces that come up later only join
    // on the next JoinGroup
    // loopback-only listening has nothing to join and nothing to fail
    public bool JoinGroup(IPAddress group)
    {
        lock (_groups)
        {
            if (_groups.TryGetValue(group, out int holders))
            {
                _groups[group] = holders + 1;
                return true;
            }
            var locals = AttachedNetworks.Addresses();
            bool joined = locals.Count == 0 && TryMembership(SocketOptionName.AddMembership, new MulticastOption(group));
            foreach (var local in locals)
                joined |= TryMembership(SocketOptionName.AddMembership, new MulticastOption(group, local));
            _groups[group] = 1;
            return joined;
        }
    }

    public void LeaveGroup(IPAddress group)
    {
        lock (_groups)
        {
            if (!_groups.TryGetValue(group, out int holders))
                return;
            if (holders > 1)
            {
                _groups[group] = holders - 1;
                return;
            }
            _groups.Remove(group);
            var locals = AttachedNetworks.Addresses();
            if (locals.Count == 0)
                TryMembership(SocketOptionName.DropMembership, new MulticastOption(group));
            foreach (var local in locals)
                TryMembership(SocketOptionName.DropMembership, new MulticastOption(group, local));
        }
    }

    private bool TryMembership(SocketOptionName what, MulticastOption option)
    {
        try
        {
            _socket.SetSocketOption(SocketOptionLevel.IP, what, option);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return false;
        }
    }

    public void Close()
    {
        _closed = true;
        try
        {
            _socket.Dispose();
        }
        catch (Exception)
        {
        }
    }

    private void Read()
    {
        var buffer = new byte[UdpLimits.MaxDatagramBytes];
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        while (!_closed)
        {
            int length;
            try
            {
                length = _socket.ReceiveFrom(buffer, ref from);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException) when (!_closed)
            {
                // Windows reports earlier send failures on the next read. Oversized datagrams also fail here;
                // neither should stop the listener - xlinka
                continue;
            }
            catch (SocketException)
            {
                return;
            }

            var sender = ((IPEndPoint)from).Address;
            if (AttachedNetworks.IsOutside(sender) || !_budget.TryTake(length))
            {
                Interlocked.Increment(ref _dropped);
                continue;
            }
            foreach (var consumer in _consumers)
            {
                try
                {
                    consumer.Received(buffer.AsSpan(0, length), sender);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"UDP port {Port}: a consumer failed on a datagram ({ex.GetType().Name})");
                }
            }
        }
    }
}
