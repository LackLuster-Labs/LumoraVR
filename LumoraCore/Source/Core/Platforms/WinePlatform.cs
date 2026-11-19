// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// platform names cannot distinguish Wine so detect ntdll exports
// keep returned strings as pointers because they are static and must not be freed by marshalling - xlinka
public static class WinePlatform
{
    public static bool IsWine { get; }

    // wine version like "9.0", null when not on wine
    public static string? Version { get; }

    // the REAL host OS from wine_get_host_version ("Linux", "Darwin") plus kernel release
    // older wine doesnt export it ffs so this can be null while IsWine is true
    public static string? HostSystem { get; }
    public static string? HostRelease { get; }

    public static bool IsProton { get; }

    public static bool IsSimulated { get; }

    private const string SimulateFlag = "--simulate-wine";

    static WinePlatform()
    {
        // raw command line not a launcher helper, this runs from a static ctor in core and cant depend on anything
        // being up yet
        foreach (var arg in Environment.GetCommandLineArgs())
        {
            if (!string.Equals(arg?.Trim(), SimulateFlag, StringComparison.OrdinalIgnoreCase))
                continue;
            IsWine = true;
            IsSimulated = true;
            Version = "simulated";
            HostSystem = "Linux";
            HostRelease = "simulated";
            IsProton = true;
            return;
        }

        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            // ntdll is always mapped in a windows process, this resolves the existing handle, loads nothing
            if (!NativeLibrary.TryLoad("ntdll.dll", out var ntdll))
                return;

            if (!NativeLibrary.TryGetExport(ntdll, "wine_get_version", out var getVersion))
                return;

            var version = Marshal.GetDelegateForFunctionPointer<WineGetVersion>(getVersion)();
            if (version == IntPtr.Zero)
                return;

            Version = Marshal.PtrToStringAnsi(version);
            IsWine = true;

            // exported since wine 1.x but not guaranteed, missing is fine
            if (NativeLibrary.TryGetExport(ntdll, "wine_get_host_version", out var getHost))
            {
                Marshal.GetDelegateForFunctionPointer<WineGetHostVersion>(getHost)(out var sysname, out var release);
                if (sysname != IntPtr.Zero)
                    HostSystem = Marshal.PtrToStringAnsi(sysname);
                if (release != IntPtr.Zero)
                    HostRelease = Marshal.PtrToStringAnsi(release);
            }
        }
        catch
        {
            return;
        }

        IsProton =
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_CLIENT_INSTALL_PATH"));
    }

    // one line for logs and bug reports, "Windows" on real windows
    public static string Describe()
    {
        if (!IsWine)
            return OperatingSystem.IsWindows() ? "Windows (native)" : "not Windows";

        if (IsSimulated)
            return $"SIMULATED Wine ({SimulateFlag}); this is really Windows";

        var layer = IsProton ? "Proton" : "Wine";
        var host = HostSystem == null
            ? "unknown host"
            : string.IsNullOrEmpty(HostRelease) ? HostSystem : $"{HostSystem} {HostRelease}";
        return $"{layer} {Version ?? "?"} on {host}";
    }

    private static bool _logged;

    public static void LogOnce()
    {
        if (_logged)
            return;
        _logged = true;

        if (!IsWine)
            return;

        LumoraLogger.Log($"Platform: running under {Describe()}. Windows-only host integrations are off; " +
                         "host processes and the host registry are not visible from inside the prefix.");
    }

    // const char * CDECL wine_get_version(void)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr WineGetVersion();

    // void CDECL wine_get_host_version(const char **sysname, const char **release)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void WineGetHostVersion(out IntPtr sysname, out IntPtr release);
}
