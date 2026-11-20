// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Desktop;

// Android must be detected before Linux and Wine cannot provide host-desktop capture
// Wayland needs the portal rather than XWayland screen capture - xlinka
public static class DesktopPlatform
{
    private static readonly Lazy<IDesktopBackend?> _backend = new(Pick);

    public static IDesktopBackend? Backend => _backend.Value;

    public static bool IsSupported => Backend != null;

    private static IDesktopBackend? Pick()
    {
        try
        {
            if (OperatingSystem.IsAndroid())
                return null;
            if (OperatingSystem.IsWindows())
                return Engine.IsWine ? null : new WindowsDesktopBackend();
            if (OperatingSystem.IsLinux())
            {
                if (IsWaylandSession())
                    return PortalDesktopBackend.TryCreate();
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
                    return X11DesktopBackend.TryCreate();
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"DesktopPlatform: no desktop capture: {ex.Message}");
        }
        return null;
    }

    private static bool IsWaylandSession()
        => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
            || string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);
}
