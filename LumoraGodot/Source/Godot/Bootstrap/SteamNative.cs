// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
#if GODOT_PC

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Steamworks;

namespace Lumora.Source.Godot.Bootstrap;

internal static class SteamNative
{
    private static bool _registered;

    internal static void Initialize()
    {
        if (!OperatingSystem.IsMacOS() || _registered)
            return;
        NativeLibrary.SetDllImportResolver(typeof(SteamAPI).Assembly, Resolve);
        _registered = true;
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != "steam_api")
            return IntPtr.Zero;

        const string file = "libsteam_api.dylib";
        string? assemblyDirectory = Path.GetDirectoryName(assembly.Location);
        if (!string.IsNullOrEmpty(assemblyDirectory))
        {
            string local = Path.Combine(assemblyDirectory, file);
            if (File.Exists(local))
                return NativeLibrary.Load(local);
        }

        string besideApp = Path.Combine(AppContext.BaseDirectory, file);
        if (File.Exists(besideApp))
            return NativeLibrary.Load(besideApp);

        // Godot can load the assembly from bytes so Location is empty in the app bundle - xlinka
        string? executableDirectory = Path.GetDirectoryName(global::Godot.OS.GetExecutablePath());
        if (string.IsNullOrEmpty(executableDirectory))
            return IntPtr.Zero;
        string resources = Path.GetFullPath(Path.Combine(executableDirectory, "..", "Resources"));
        if (!Directory.Exists(resources))
            return IntPtr.Zero;
        string architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        foreach (string directory in Directory.EnumerateDirectories(resources, $"data_*_macos_{architecture}"))
        {
            string candidate = Path.Combine(directory, file);
            if (File.Exists(candidate))
                return NativeLibrary.Load(candidate);
        }
        return IntPtr.Zero;
    }
}
#endif
