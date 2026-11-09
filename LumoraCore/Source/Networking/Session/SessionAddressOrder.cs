// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Lumora.Core.Networking.Session;

// try the node's TCP gate after punching and before UDP relay; retain relay for networks blocking TCP
// when the node probe indicates blocked UDP, skip punch and relay and shorten other UDP attempts - xlinka
public static class SessionAddressOrder
{
    private const string PunchOnly = Lumora.Nexus.Transport.LNL.LNLNetworkManager.PunchOnlyTag;
    private const string RelayOnly = Lumora.Nexus.Transport.LNL.LNLNetworkManager.RelayOnlyTag;

    private const string NatScheme = Lumora.Nexus.Transport.LNL.LNLNetworkManager.NAT_SCHEME;
    private const string DirectScheme = Lumora.Nexus.Transport.LNL.LNLNetworkManager.SCHEME;
    private const string QuicScheme = Lumora.Nexus.Transport.LNQ.LNQSupport.Scheme;
    private const string TcpScheme = Lumora.Nexus.Transport.LNT.LNTNetworkManager.SCHEME;
    private const string TcpNodeScheme = Lumora.Nexus.Transport.LNT.LNTNetworkManager.NAT_SCHEME;
    private const string SteamScheme = "steam";

    // network settings win, node addresses drop when punch and relay are both off and Steam goes first, last or not
    // at all as picked
    // IPv6 drops when its off or unavailable
    public static List<Uri> Order(IEnumerable<Uri> addresses)
    {
        var given = WithNodeTcp(addresses.Where(a => a != null).ToList());
        CheckNodeUdp(given);
        var networks = LocalNetworks();
        var ordered = given
            .Where(a => a != null && Allowed(a))
            .Distinct()
            .Select((address, index) => (address, index, rank: Rank(address, networks)))
            .OrderBy(t => t.rank)
            .ThenBy(t => t.index)
            .Select(t => t.address)
            .ToList();
        return TcpBeforeRelay(ordered);
    }

    // node over udp with the same sessions tcp gate listed = punch alone, then tcp, then the udp relay alone
    private static List<Uri> TcpBeforeRelay(List<Uri> ordered)
    {
        var result = new List<Uri>(ordered.Count + 2);
        var placed = new HashSet<Uri>();
        foreach (var address in ordered)
        {
            if (placed.Contains(address))
                continue;
            placed.Add(address);
            var tcp = Is(address, NatScheme)
                ? ordered.FirstOrDefault(a => Is(a, TcpNodeScheme) && !placed.Contains(a)
                    && string.Equals(a.AbsolutePath, address.AbsolutePath, StringComparison.Ordinal))
                : null;
            if (tcp == null)
            {
                result.Add(address);
                continue;
            }
            placed.Add(tcp);
            if (Lumora.Nexus.Transport.NetworkOptions.AllowPunch)
                result.Add(new UriBuilder(address) { Fragment = PunchOnly }.Uri);
            result.Add(tcp);
            result.Add(new UriBuilder(address) { Fragment = RelayOnly }.Uri);
        }
        return result;
    }

    // private addresses can refer to another LAN; local replies should arrive within milliseconds.
    // direct public connections get five seconds. Relay route setup needs the full timeout - xlinka
    public static int ConnectTimeoutMs(Uri address)
    {
        if (Is(address, NatScheme))
            return 20000;
        // a failed node UDP probe justifies a short direct-UDP timeout - xlinka
        if ((Is(address, DirectScheme) || Is(address, QuicScheme)) && Lumora.Nexus.Transport.NodeUdpCheck.UdpLooksBlocked)
            return BlockedUdpTimeoutMs;
        // QUIC and direct TCP answer in a round trip or never, through the gate the node rings the host, up to 10 s
        if (Is(address, QuicScheme) || Is(address, TcpScheme))
            return 8000;
        if (Is(address, TcpNodeScheme))
            return 15000;
        if (Is(address, SteamScheme))
            return 16000;
        if (Is(address, DirectScheme) && IPAddress.TryParse(address.DnsSafeHost, out var ip))
        {
            // private ranges overlap between networks so advertised LAN addresses need a short timeout - xlinka
            if (ip.AddressFamily == AddressFamily.InterNetwork && (IPAddress.IsLoopback(ip) || IsPrivate(ToUInt(ip))))
                return 1500;
            return 5000;
        }
        return 10000;
    }

    private static bool Allowed(Uri address)
    {
        if (Is(address, QuicScheme) || Is(address, TcpScheme) || Is(address, TcpNodeScheme))
        {
            if (Lumora.Nexus.Transport.NetworkManagerRegistry.FindForScheme(address.Scheme) == null)
                return false;
            if (!Is(address, QuicScheme) && !Lumora.Nexus.Transport.NetworkOptions.AllowTcp)
                return false;
            if (Is(address, TcpNodeScheme) && !Lumora.Nexus.Transport.NetworkOptions.AllowRelay)
                return false;
            return address.HostNameType != UriHostNameType.IPv6
                   || (IPAddress.TryParse(address.DnsSafeHost, out var v6) && (IPAddress.IsLoopback(v6) || Lumora.Nexus.Transport.NetworkOptions.UsesIpv6));
        }
        if (Is(address, NatScheme))
            return Lumora.Nexus.Transport.NetworkOptions.UsesNodes
                   && (address.HostNameType != UriHostNameType.IPv6 || Lumora.Nexus.Transport.NetworkOptions.UsesIpv6)
                   && !(NodeEndPoint(address) is { } node && Lumora.Nexus.Transport.NodeUdpCheck.Answers(node) == false);
        if (Is(address, SteamScheme))
            return EngineSettings.SteamConnections != EngineSettings.SteamJoin.Off;
        if (Is(address, DirectScheme) && address.HostNameType == UriHostNameType.IPv6)
            return IPAddress.TryParse(address.DnsSafeHost, out var ip) && (IPAddress.IsLoopback(ip) || Lumora.Nexus.Transport.NetworkOptions.UsesIpv6);
        return true;
    }

    private static double Rank(Uri address, List<(uint Address, uint Mask)> networks)
    {
        if (Is(address, NatScheme))
            return address.HostNameType == UriHostNameType.IPv6 ? 2 : 3;
        if (Is(address, TcpNodeScheme))
            return 3.7;
        if (Is(address, QuicScheme) || Is(address, TcpScheme))
        {
            // ranked like the same address over LNL, a foreign private one stays last
            var asDirect = new UriBuilder(address) { Scheme = DirectScheme }.Uri;
            int place = (int)Rank(asDirect, networks);
            if (place >= 5)
                return 5;
            if (Is(address, TcpScheme))
                return 3.5;
            return Lumora.Nexus.Transport.NetworkOptions.PreferQuic ? place - 0.5 : 3.3;
        }
        if (Is(address, SteamScheme) && EngineSettings.SteamConnections == EngineSettings.SteamJoin.Prefer)
            return -1;
        if (!Is(address, DirectScheme))
            return 4;
        if (!IPAddress.TryParse(address.DnsSafeHost, out var ip))
            return 1;
        if (IPAddress.IsLoopback(ip))
            return 0;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return Lumora.Nexus.Transport.HostAddresses.IsGlobalIpv6(ip) ? 1 : 5;
        uint value = ToUInt(ip);
        foreach (var (local, mask) in networks)
        {
            if ((value & mask) == (local & mask))
                return 0;
        }
        return IsPrivate(value) ? 5 : 1;
    }

    private static bool Is(Uri address, string scheme) => string.Equals(address.Scheme, scheme, StringComparison.OrdinalIgnoreCase);

    private const int BlockedUdpTimeoutMs = 1000;
    private static readonly TimeSpan NodeUdpWait = TimeSpan.FromMilliseconds(1200);

    private static System.Net.IPEndPoint? NodeEndPoint(Uri address)
        => IPAddress.TryParse(address.DnsSafeHost, out var ip) && address.Port is > 0 and <= 65535
            ? new System.Net.IPEndPoint(ip, address.Port)
            : null;

    // one UDP ping per node, once a minute at most. off the main thread only, a frame never waits on the network
    private static void CheckNodeUdp(List<Uri> addresses)
    {
        var nodes = addresses
            .Where(a => (Is(a, NatScheme) || Is(a, TcpNodeScheme))
                        && (a.HostNameType != UriHostNameType.IPv6 || Lumora.Nexus.Transport.NetworkOptions.UsesIpv6))
            .Select(NodeEndPoint)
            .Where(n => n != null && Lumora.Nexus.Transport.NodeUdpCheck.Answers(n) == null)
            .Select(n => n!)
            .ToList();
        if (nodes.Count == 0 || !System.Threading.Thread.CurrentThread.IsThreadPoolThread)
            return;
        try
        {
            Lumora.Nexus.Transport.NodeUdpCheck.CheckAsync(nodes, NodeUdpWait).Wait(NodeUdpWait + TimeSpan.FromMilliseconds(400));
        }
        catch (AggregateException)
        {
        }
    }

    // lnl-nat addresses whose node lists a TCP gate also get an lnt-nat entry, unless already there
    private static List<Uri> WithNodeTcp(List<Uri> addresses)
    {
        if (Lumora.Nexus.Transport.NetworkManagerRegistry.FindForScheme(TcpNodeScheme) == null
            || !addresses.Any(a => Is(a, NatScheme)))
            return addresses;
        var nodes = Lumora.Nexus.Cloud.NetworkNodeDirectory.Cached;
        if (nodes.Count == 0 && System.Threading.Thread.CurrentThread.IsThreadPoolThread)
        {
            try
            {
                nodes = Lumora.Nexus.Cloud.NetworkNodeDirectory.GetAsync().Wait(TimeSpan.FromSeconds(2))
                    ? Lumora.Nexus.Cloud.NetworkNodeDirectory.Cached
                    : nodes;
            }
            catch (AggregateException)
            {
            }
        }
        var result = new List<Uri>(addresses);
        foreach (var nat in addresses.Where(a => Is(a, NatScheme)))
        {
            var node = nodes.FirstOrDefault(n => n.Port == nat.Port
                && (string.Equals(n.Address, nat.DnsSafeHost, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n.Address6, nat.DnsSafeHost, StringComparison.OrdinalIgnoreCase)));
            if (Lumora.Nexus.Transport.LNT.LNTNetworkManager.NodeUriFor(nat, node) is { } overTcp && !result.Contains(overTcp))
                result.Add(overTcp);
        }
        return result;
    }

    // 10/8, 172.16/12, 192.168/16, link-local 169.254/16 and carrier NAT 100.64/10
    private static bool IsPrivate(uint ip)
        => (ip & 0xFF000000) == 0x0A000000
        || (ip & 0xFFF00000) == 0xAC100000
        || (ip & 0xFFFF0000) == 0xC0A80000
        || (ip & 0xFFFF0000) == 0xA9FE0000
        || (ip & 0xFFC00000) == 0x64400000;

    private static List<(uint Address, uint Mask)> LocalNetworks()
    {
        var networks = new List<(uint, uint)>();
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus != OperationalStatus.Up)
                    continue;
                foreach (var unicast in card.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(unicast.Address))
                        continue;
                    var mask = unicast.IPv4Mask;
                    networks.Add((ToUInt(unicast.Address),
                        mask != null && mask.AddressFamily == AddressFamily.InterNetwork ? ToUInt(mask) : 0xFFFFFFFF));
                }
            }
        }
        catch
        {
            // no NIC list, nothing counts as same-network. Steam still goes ahead of private addresses
        }
        return networks;
    }

    private static uint ToUInt(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }
}
