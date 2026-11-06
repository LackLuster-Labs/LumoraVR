// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.Udp;

// first interface lookup can block so keep it off-frame
// treat lighting range 2.0.0.0/8 as local only when a real interface is attached there - xlinka
internal static class AttachedNetworks
{
    private const int LightingNet = 2;
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5);

    private static (uint Address, uint Mask)[]? _networks;
    private static long _readAt;
    private static int _refreshing;

    private static (uint Address, uint Mask)[] Current
    {
        get
        {
            var networks = Volatile.Read(ref _networks);
            if (networks == null)
            {
                Refresh();
                return Volatile.Read(ref _networks)!;
            }
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref _readAt)) >= Fresh && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            {
                _ = Task.Run(() =>
                {
                    Refresh();
                    Volatile.Write(ref _refreshing, 0);
                });
            }
            return networks;
        }
    }

    private static void Refresh()
    {
        var read = ReadInterfaces();
        var networks = new (uint Address, uint Mask)[read.Length];
        for (int i = 0; i < read.Length; i++)
            networks[i] = (ToNumber(read[i].Address), ToNumber(read[i].Mask));
        Volatile.Write(ref _readAt, Stopwatch.GetTimestamp());
        Volatile.Write(ref _networks, networks);
    }

    // true past the local network, the rule every UDP port here uses for datagrams and packets
    public static bool IsOutside(IPAddress? address)
    {
        if (!WebAddressFilter.IsPublic(address))
            return false;
        return !(TryNumber(address, out uint number) && number >> 24 == LightingNet && Holds(number));
    }

    private static bool Holds(uint number)
    {
        foreach (var (address, mask) in Current)
        {
            if ((number & mask) == (address & mask))
                return true;
        }
        return false;
    }

    // broadcast address of a local network. a socket with broadcast off may or may not refuse it on its own
    public static bool IsBroadcast(IPAddress? address)
    {
        if (!TryNumber(address, out uint number))
            return false;
        foreach (var (network, mask) in Current)
        {
            if (HasBroadcast(mask) && number == (network | ~mask))
                return true;
        }
        return false;
    }

    // directed, one per network. never the limited broadcast, nothing past the local network
    public static List<IPAddress> Broadcasts()
    {
        var broadcasts = new List<IPAddress>();
        foreach (var (network, mask) in Current)
        {
            if (!HasBroadcast(mask))
                continue;
            var address = FromNumber(network | ~mask);
            if (!IsOutside(address))
                broadcasts.Add(address);
        }
        return broadcasts;
    }

    // directed broadcast of the peer's network, null if it's on none here that has one
    public static IPAddress? BroadcastFacing(IPAddress? peer)
    {
        if (!TryNumber(peer, out uint number))
            return null;
        foreach (var (network, mask) in Current)
        {
            if ((number & mask) == (network & mask) && HasBroadcast(mask))
            {
                var address = FromNumber(network | ~mask);
                return IsOutside(address) ? null : address;
            }
        }
        return null;
    }

    public static List<IPAddress> Addresses()
    {
        var addresses = new List<IPAddress>();
        foreach (var (address, _) in Current)
            addresses.Add(FromNumber(address));
        return addresses;
    }

    // our address as seen from the peer's network
    public static IPAddress AddressFacing(IPAddress peer)
    {
        if (IPAddress.IsLoopback(peer))
            return IPAddress.Loopback;
        if (TryNumber(peer, out uint number))
        {
            foreach (var (address, mask) in Current)
            {
                if ((number & mask) == (address & mask))
                    return FromNumber(address);
            }
        }
        return IPAddress.Any;
    }

    // /31 and /32 have no broadcast address
    private static bool HasBroadcast(uint mask) => mask != 0 && ~mask >= 3;

    private static (IPAddress Address, IPAddress Mask)[] ReadInterfaces()
    {
        var networks = new List<(IPAddress, IPAddress)>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && unicast.IPv4Mask != null)
                        networks.Add((unicast.Address, unicast.IPv4Mask));
                }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or NotImplementedException)
        {
        }
        return networks.ToArray();
    }

    private static bool TryNumber(IPAddress? address, out uint number)
    {
        number = 0;
        if (address is not { AddressFamily: AddressFamily.InterNetwork })
            return false;
        number = ToNumber(address);
        return true;
    }

    private static uint ToNumber(IPAddress address)
    {
        Span<byte> bytes = stackalloc byte[4];
        if (!address.TryWriteBytes(bytes, out int written) || written != 4)
            return 0;
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static IPAddress FromNumber(uint number)
        => new(new[] { (byte)(number >> 24), (byte)(number >> 16), (byte)(number >> 8), (byte)number });
}
