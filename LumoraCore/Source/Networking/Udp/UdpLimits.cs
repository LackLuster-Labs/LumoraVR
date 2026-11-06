// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Udp;

// socket limits apply per machine across all worlds - xlinka
public static class UdpLimits
{
    // max IPv4 UDP payload
    public const int MaxDatagramBytes = 65507;

    public const int MaxListeningPorts = 32;
    public const int MaxConsumersPerPort = 64;
    public const int MaxSenders = 64;
    public const int MaxQueuedSends = 1024;

    // per listening port, past these a datagram is read and dropped before decoding
    public const int ReceivePacketsPerSecond = 20000;
    public const long ReceiveBytesPerSecond = 32L * 1024 * 1024;

    // all senders together, so an allowed target still can't be flooded
    public const int SendPacketsPerSecond = 20000;
    public const long SendBytesPerSecond = 32L * 1024 * 1024;
}
