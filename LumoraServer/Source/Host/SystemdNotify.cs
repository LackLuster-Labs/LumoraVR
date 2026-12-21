// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net.Sockets;
using System.Text;

namespace Lumora.Server.Host;

// a Type=notify unit learns the server is ready or stopping. nothing happens when NOTIFY_SOCKET isn't set - xlinka
public static class SystemdNotify
{
    // half the unit's WatchdogSec, 0 when it set none. pinged from the frame, so a stuck frame gets the process
    // restarted - xlinka
    public static double WatchdogSeconds
    {
        get
        {
            var text = Environment.GetEnvironmentVariable("WATCHDOG_USEC");
            return long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long usec) && usec > 0
                ? usec / 2_000_000.0
                : 0;
        }
    }

    public static bool Send(string state)
    {
        var path = Environment.GetEnvironmentVariable("NOTIFY_SOCKET");
        if (string.IsNullOrEmpty(path) || OperatingSystem.IsWindows())
            return false;
        try
        {
            // a leading @ is an abstract socket, its name starts with a zero byte - xlinka
            if (path[0] == '@')
                path = "\0" + path.Substring(1);
            using var socket = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(path));
            socket.Send(Encoding.UTF8.GetBytes(state));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
