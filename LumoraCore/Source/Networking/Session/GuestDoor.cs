// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Lumora.Core.Localization;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Session;

// someone with no account only gets in over the local network. bans stick to accounts and their machines, a guest
// out on the internet had neither, so a banned person just signed out and walked back in. no service needed for any
// of this, an offline LAN party keeps working exactly as it did - xlinka
public static class GuestDoor
{
    // the host sends this as is, the joiner's machine shows it from its refusal table. older builds show it raw so it
    // has to read fine on its own
    public const string Refusal = "You need an account to join public sessions. Sign in or make one. Without an account you can still join sessions on your own network.";

    public static readonly LocaleText RefusalText = "Session.Join.NeedsAccount".AsLocale(Refusal);

    // direct links only. a relay node or the store's network carries the traffic for whoever, wherever they are
    private static readonly HashSet<string> DirectSchemes = new(StringComparer.OrdinalIgnoreCase) { "lnl", "lnt", "lnq" };
    private static readonly HashSet<string> DirectTransports = new(StringComparer.Ordinal) { "LNL", "TCP", "QUIC" };

    // the joining side, nothing connects yet: a guest keeps only the addresses on its own network
    public static List<Uri> LocalOnly(IReadOnlyList<Uri> uris)
    {
        var local = new List<Uri>();
        foreach (var uri in uris)
        {
            if (IsLocalJoin(uri))
                local.Add(uri);
        }
        return local;
    }

    public static bool IsLocalJoin(Uri? uri)
    {
        if (uri == null || !DirectSchemes.Contains(uri.Scheme))
            return false;
        var host = uri.Host.Trim('[', ']');
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;
        return IPAddress.TryParse(host, out var address) && IsLocalAddress(address);
    }

    // the host side: the address the guest really came from, on a direct link
    public static bool IsLocalConnection(IConnection? connection)
        => connection != null && !connection.ViaRelay && DirectTransports.Contains(connection.TransportName)
            && connection.IP != null && IsLocalAddress(connection.IP);

    // private ranges, link-local and this machine. the shared range carriers hand out (100.64/10) is not anyones home
    // network even though it looks private, so it doesnt count
    public static bool IsLocalAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return true;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] == 10
                || bytes[0] == 172 && bytes[1] is >= 16 and <= 31
                || bytes[0] == 192 && bytes[1] == 168
                || bytes[0] == 169 && bytes[1] == 254;
        }
        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || (bytes[0] & 0xFE) == 0xFC;
    }
}
