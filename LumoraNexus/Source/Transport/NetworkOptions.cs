// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Transport;

public static class NetworkOptions
{
    private static volatile string _preferredNode = "";
    private static volatile bool _allowPunch = true;
    private static volatile bool _allowRelay = true;
    private static volatile bool _allowIpv6 = true;
    private static volatile bool _allowTcp = true;
    private static volatile bool _preferQuic;

    // id from the official node list. empty or not listed right now = nearest by round trip, rest as fallbacks
    public static string PreferredNode
    {
        get => _preferredNode;
        set
        {
            var picked = value?.Trim() ?? "";
            if (_preferredNode == picked)
                return;
            _preferredNode = picked;
            NodeChoiceChanged?.Invoke();
        }
    }

    // raised when a different node is picked so a hosted session moves right away
    public static event Action? NodeChoiceChanged;

    // joining through a node always punches before relaying. punch off starts at the relay, relay off stops after the
    // punch
    // both off skips the node address entirely
    public static bool AllowPunch
    {
        get => _allowPunch;
        set => _allowPunch = value;
    }

    public static bool AllowRelay
    {
        get => _allowRelay;
        set => _allowRelay = value;
    }

    public static bool UsesNodes => _allowPunch || _allowRelay;

    public static bool AllowIpv6
    {
        get => _allowIpv6;
        set => _allowIpv6 = value;
    }

    // IPv6 allowed in settings and this machine has a public IPv6 address
    public static bool UsesIpv6 => _allowIpv6 && HostAddresses.HasGlobalIpv6;

    // TCP through the hosts node goes right after a failed punch, before the nodes UDP relay. its a relay too so it
    // needs AllowRelay as well
    // TCP straight to the host waits till every UDP route has failed
    public static bool AllowTcp
    {
        get => _allowTcp;
        set => _allowTcp = value;
    }

    // try QUIC to the host before LNL, not after every UDP route has failed
    public static bool PreferQuic
    {
        get => _preferQuic;
        set => _preferQuic = value;
    }
}
