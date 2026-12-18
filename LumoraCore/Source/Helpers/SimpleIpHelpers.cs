// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Net.Sockets;

namespace Lumora.Core.Helpers
{
    // probe ports by binding because listener enumeration is unsupported on Android and misses reserved sockets - xlinka
    internal class SimpleIpHelpers
    {
        private static readonly int minPort = 49152;
        private static readonly int maxPort = 65535;

        public static int GetAvailablePortUdpOrThrow(int maxAtemptsint)
            => GetAvailablePortUdp(maxAtemptsint) ?? throw new Exception("No available ports found");

        public static int GetAvailablePortTcpOrThrow(int maxAtemptsint)
            => GetAvailablePortTcp(maxAtemptsint) ?? throw new Exception("No available ports found");

        public static int? GetAvailablePortUdp(int maxAtemptsint)
            => Probe(maxAtemptsint, ProtocolType.Udp, SocketType.Dgram);

        // ports above the hosting port that further hosted worlds may take
        public const int HostingPortSpan = 32;

        // first free port from the settings hosting port, what a forwarded range needs, any free one when unset or
        // the range is full. the TCP transport listens on the same number, so a port only one side has free is taken
        // too, or the TCP listener got skipped and joiners whose network blocks UDP could not get in - xlinka
        public static ushort HostingPortUdp()
        {
            int first = EngineSettings.HostingPort;
            if (first > 0)
            {
                for (int port = first; port < first + HostingPortSpan && port <= ushort.MaxValue; port++)
                {
                    if (CanHost(port))
                        return (ushort)port;
                }
                Logging.Logger.Warn($"[lnl] Hosting ports {first}-{first + HostingPortSpan - 1} are all taken; using any free port");
            }
            var rand = new Random();
            for (int i = 0; i < 10; i++)
            {
                int port = rand.Next(minPort, maxPort);
                if (CanHost(port))
                    return (ushort)port;
            }
            return (ushort)(GetAvailablePortUdp(10) ?? 6000);
        }

        private static bool CanHost(int port)
            => CanBind(port, ProtocolType.Udp, SocketType.Dgram) && CanBind(port, ProtocolType.Tcp, SocketType.Stream);

        public static int? GetAvailablePortTcp(int maxAtemptsint)
            => Probe(maxAtemptsint, ProtocolType.Tcp, SocketType.Stream);

        private static int? Probe(int attempts, ProtocolType protocol, SocketType socketType)
        {
            var rand = new Random();
            for (var i = 0; i < System.Math.Max(attempts, 1); i++)
            {
                int port = rand.Next(minPort, maxPort);
                if (CanBind(port, protocol, socketType))
                    return port;
            }
            return null;
        }

        private static bool CanBind(int port, ProtocolType protocol, SocketType socketType)
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, socketType, protocol);
                socket.Bind(new IPEndPoint(IPAddress.Any, port));
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
        }
    }
}
