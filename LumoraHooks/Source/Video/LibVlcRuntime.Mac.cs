// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

#if GODOT_PC
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace Lumora.Godot.Hooks.Video;

public static partial class LibVlcRuntime
{
    private static nint _macLibvlc;

    private static string PrepareMac()
    {
        string rid = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "osx-arm64",
            Architecture.X64 => "osx-x64",
            _ => throw new PlatformNotSupportedException("No libVLC bundle for this Mac architecture"),
        };
        foreach (string? root in CandidateRoots())
        {
            if (string.IsNullOrEmpty(root))
                continue;
            string bundle = Path.Combine(root, "libvlc", rid);
            string library = Path.Combine(bundle, "lib", "libvlc.dylib");
            if (!File.Exists(library))
                continue;

            // dyld needs the bundles relative install names, /Applications/VLC.app isnt a dependency - xlinka
            SetNativeEnvironment("VLC_PLUGIN_PATH", Path.Combine(bundle, "plugins"));
            SetNativeEnvironment("VLC_DATA_PATH", Path.Combine(bundle, "share"));
            _macLibvlc = NativeLibrary.Load(library);
            NativeLibrary.SetDllImportResolver(typeof(LibVLC).Assembly, ResolveMac);
            return bundle;
        }
        throw new DllNotFoundException($"The {rid} libVLC bundle is missing from this install");
    }

    private static nint ResolveMac(string name, Assembly assembly, DllImportSearchPath? searchPath)
        => name is "libvlc" or "libvlc.dylib" ? _macLibvlc : IntPtr.Zero;
}
#endif
