// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net.Quic;
using System.Runtime.Versioning;
using Lumora.Nexus.Security;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Transport.LNQ;

// QUIC needs msquic so Windows 11 or Server 2022, which our Windows builds ship, or Linux with libmsquic installed
// none on Android, Quest or Pico. missing = transport never registers, nothing gets advertised and lnq addresses get
// skipped on join -xlinka
public static class LNQSupport
{
    public const string Scheme = "lnq";

    private static bool? _available;

    [SupportedOSPlatformGuard("windows")]
    [SupportedOSPlatformGuard("linux")]
    [SupportedOSPlatformGuard("macos")]
    public static bool IsAvailable => _available ??= Probe();

    private static bool Probe()
    {
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
            return false;
        // the session certificate's key lives in the platform's own TLS, managed P-256 can't stand in there -xlinka
        if (P256.UseManaged)
        {
            LumoraLogger.Log("[QUIC] Not available: the platform crypto has no P-256 for the session certificate; QUIC addresses are skipped");
            return false;
        }
        try
        {
            bool supported = QuicListener.IsSupported && QuicConnection.IsSupported;
            if (!supported)
                LumoraLogger.Log("[QUIC] Not available on this system (no msquic); QUIC addresses are skipped");
            return supported;
        }
        catch (Exception ex)
        {
            LumoraLogger.Log($"[QUIC] Not available: {ex.Message}");
            return false;
        }
    }
}
