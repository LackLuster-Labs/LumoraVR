// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;
using System.Net.Sockets;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.Dmx;

// limits for every DMX transport, per machine across every world. channels are 1-based, 1 to 512
public static class DmxRules
{
    public const int ChannelCount = 512;

    // DMX512's max rate. with MaxUniverses it caps what leaves this machine at 1408 packets/s
    public const float MaxPacketsPerSecond = 44f;
    public const float MinPacketsPerSecond = 1f;

    // seconds, fixtures treat silence as signal loss
    public const double KeepAliveSeconds = 0.9;

    // senders and receivers combined, any protocol
    public const int MaxUniverses = 32;

    public const float DefaultChangeEventsPerSecond = 20f;
    public const float MaxChangeEventsPerSecond = 44f;

    // syncs per second, per target and machine-wide. no point syncing faster than the levels it releases
    public const float MaxSyncsPerSecond = 44f;
    public const int MaxSyncsPerSecondOverall = 176;

    // stop notices and sACN discovery, rate held however the sender is toggled
    public const float GoodbyesPerSecond = 4f;
    public const float DiscoveriesPerSecond = 1f;

    // On Source Lost events per second per receiver, and how many queue
    public const int SourceEventsPerSecond = 20;
    public const int WaitingSourceEvents = 16;

    // seconds between silent-source sweeps
    public const double SourceSweepSeconds = 0.1;

    public static bool IsChannel(int channel) => channel is >= 1 and <= ChannelCount;

    public static bool IsRun(int startChannel, int count) => IsChannel(startChannel) && count >= 0 && startChannel - 1 + count <= ChannelCount;

    // this machine and its LAN only, no multicast or broadcast
    public static bool MayReach(IPAddress? address)
        => address is { AddressFamily: AddressFamily.InterNetwork } && WebAddressFilter.IsReachable(address) && !AttachedNetworks.IsOutside(address);

    public static float Clamped(float perSecond, float most)
    {
        if (float.IsNaN(perSecond) || perSecond < MinPacketsPerSecond)
            return MinPacketsPerSecond;
        return perSecond > most ? most : perSecond;
    }
}
