// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace Lumora.Core.Networking.Udp;

// share one listener per local port across worlds; callers must obtain WebAccess consent before joining
// this registry performs no access check - xlinka
public static class UdpPorts
{
    private static readonly object Lock = new();
    private static readonly Dictionary<int, UdpPortListener> Open = new();

    // every interface, the point is reaching a phone or a lighting desk on the local network
    internal static IPAddress BindAddress => IPAddress.Any;

    internal static int OpenCount
    {
        get
        {
            lock (Lock)
                return Open.Count;
        }
    }

    internal static bool IsOpen(int port)
    {
        lock (Lock)
            return Open.ContainsKey(port);
    }

    // null plus reason when the port can't be had, never throws
    public static UdpLease? Join(int port, IUdpConsumer consumer, out string? error)
    {
        error = null;
        lock (Lock)
        {
            if (!Open.TryGetValue(port, out var listener))
            {
                if (Open.Count >= UdpLimits.MaxListeningPorts)
                {
                    error = $"Too many ports are open on this machine (limit {UdpLimits.MaxListeningPorts})";
                    return null;
                }
                try
                {
                    listener = new UdpPortListener(port, BindAddress);
                }
                catch (Exception ex)
                {
                    error = (ex as SocketException)?.SocketErrorCode switch
                    {
                        SocketError.AddressAlreadyInUse => $"Port {port} is in use by another program",
                        SocketError.AccessDenied => $"This computer does not allow opening port {port}",
                        _ => $"Could not open port {port}",
                    };
                    return null;
                }
                Open.Add(port, listener);
            }
            if (listener.ConsumerCount >= UdpLimits.MaxConsumersPerPort)
            {
                error = $"Too many are listening on port {port} (limit {UdpLimits.MaxConsumersPerPort})";
                return null;
            }
            listener.Add(consumer);
            return new UdpLease(listener, consumer);
        }
    }

    // exclusive bind, no other program gets this port's traffic and we take nobody's. platforms without the option
    // keep their own rule
    internal static void MakeExclusive(Socket socket)
    {
        try
        {
            socket.ExclusiveAddressUse = true;
        }
        catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException)
        {
        }
    }

    internal static void Leave(UdpPortListener listener, IUdpConsumer consumer)
    {
        lock (Lock)
        {
            listener.Remove(consumer);
            if (listener.ConsumerCount > 0)
                return;
            Open.Remove(listener.Port);
            listener.Close();
        }
    }
}
