// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

#if GODOT_PC
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;
using LibVLCSharp.Shared;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks.Video;

public static partial class LibVlcRuntime
{
    private static readonly object _sync = new();
    private static bool _attempted;
    private static LibVLC? _instance;

    public static string? LogFilePath { get; private set; }

    public static string? UnavailableReason { get; private set; }

    public static bool IsAvailable => Instance != null;

    public static void WarmUp()
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            try { _ = Instance; }
            catch (Exception ex) { LumoraLogger.Debug($"LibVlcRuntime: warm-up failed: {ex.Message}"); }
        });
    }

    public static LibVLC? Instance
    {
        get
        {
            lock (_sync)
            {
                if (_attempted)
                    return _instance;
                _attempted = true;
                try
                {
                    // LibVLCSharp just refuses a directory on Linux, so the bundle loads itself and nativeDir stays null
                    string? nativeDir = OperatingSystem.IsWindows() ? FindWindowsNativeDirectory() : null;
                    if (OperatingSystem.IsWindows() && nativeDir == null)
                    {
                        UnavailableReason = "libvlc natives not found next to the executable";
                        LumoraLogger.Warn($"LibVlcRuntime: {UnavailableReason}");
                        return null;
                    }
                    string? linuxBundle = OperatingSystem.IsLinux() ? PrepareLinux() : null;
                    string? macBundle = OperatingSystem.IsMacOS() ? PrepareMac() : null;
                    if (macBundle != null)
                        nativeDir = Path.Combine(macBundle, "lib");
                    string? pluginDir = macBundle ?? nativeDir ?? linuxBundle;

                    LibVLCSharp.Shared.Core.Initialize(nativeDir);

                    // without plugins.dat every start scans and loads all hundred-odd plugin DLLs, a multi-second
                    // fucking stall
                    // libVLC only writes the cache when asked so the first run does and later runs read it
                    var args = new System.Collections.Generic.List<string>
                    {
                        "--intf=dummy",
                        "--no-osd",
                        "--no-video-title-show",
                        "--no-snapshot-preview",
                        "--no-stats",
                        "--verbose=0",
                    };
                    if (pluginDir != null && !File.Exists(Path.Combine(pluginDir, "plugins", "plugins.dat")))
                        args.Add("--reset-plugins-cache");

                    string? caDir = linuxBundle != null ? LinuxCaDirectory() : null;
                    if (caDir != null)
                    {
                        args.Add("--gnutls-dir-trust=" + caDir);
                        LumoraLogger.Log($"LibVlcRuntime: https video trusts the certificates in {caDir}");
                    }
                    string? subtitleFont = linuxBundle != null
                        && File.Exists(Path.Combine(linuxBundle, "plugins", "text_renderer", "libfreetype_plugin.so"))
                        ? "--freetype-font=DejaVu Sans" : null;
                    if (subtitleFont != null)
                        args.Add(subtitleFont);
                    try
                    {
                        _instance = new LibVLC(args.ToArray());
                    }
                    catch (Exception ex) when (caDir != null || subtitleFont != null)
                    {
                        // a missing plugin makes its options fatal to startup, even when the rest can play - xlinka
                        LumoraLogger.Warn($"LibVlcRuntime: libVLC refused optional font or certificate settings: {ex.Message}");
                        if (caDir != null)
                            args.Remove("--gnutls-dir-trust=" + caDir);
                        if (subtitleFont != null)
                            args.Remove(subtitleFont);
                        _instance = new LibVLC(args.ToArray());
                    }

                    // managed Log event unused on purpose, on Windows it shoves va_list through msvcrts vsprintf and
                    // a mishandled format is an access violation inside the runtime. no thanks -xlinka
                    try
                    {
                        // next to this runs data, a run with its own LUMORA_DATA_DIR must not write into the main installs logs
                        string logDir = Lumora.Core.Persistence.PathResolver.IsInitialized
                            ? Lumora.Core.Persistence.PathResolver.LogsPath
                            : ProjectSettings.GlobalizePath("user://logs");
                        Directory.CreateDirectory(logDir);
                        string logFile = Path.Combine(logDir, "libvlc.log");
                        // the file gets every message whatever --verbose says, megabytes of request headers a
                        // session, and video links put the users IP into a log people pass around. great
                        // debug runs only, an older runs copy is never kept -xlinka
                        if (LumoraLogger.EnableDebug)
                        {
                            LogFilePath = logFile;
                            _instance.SetLogFile(LogFilePath);
                        }
                        else
                        {
                            File.Delete(logFile);
                        }
                    }
                    catch (Exception ex)
                    {
                        LumoraLogger.Debug($"LibVlcRuntime: no libVLC log file: {ex.Message}");
                    }

                    LumoraLogger.Log($"LibVlcRuntime: libVLC {_instance.Version} ready (natives: {pluginDir ?? "system"}, log: {LogFilePath ?? "none"})");
                }
                catch (Exception ex)
                {
                    UnavailableReason = ex.Message;
                    _instance = null;
                    LumoraLogger.Warn($"LibVlcRuntime: libVLC unavailable: {ex.Message}");
                }
                return _instance;
            }
        }
    }

    // VideoLAN.LibVLC.Windows puts libvlc/<rid>/ in the build output, a godot windows export copies that output into
    // data_<name>_<arch>/ next to the .exe
    // search both, editor and exported runs resolve the assembly dir differently of course -xlinka
    private static string? FindWindowsNativeDirectory()
    {
        string rid = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X86 => "win-x86",
            Architecture.Arm64 => "win-arm64",
            _ => "win-x64",
        };

        foreach (var root in CandidateRoots())
        {
            if (string.IsNullOrEmpty(root))
                continue;
            string ridDir = Path.Combine(root, "libvlc", rid);
            if (File.Exists(Path.Combine(ridDir, "libvlc.dll")))
                return ridDir;
            string flatDir = Path.Combine(root, "libvlc");
            if (File.Exists(Path.Combine(flatDir, "libvlc.dll")))
                return flatDir;
        }
        return null;
    }

    private static nint _linuxLibvlc;
    private static bool _linuxResolverSet;

    // no LD_LIBRARY_PATH here so load bundled libraries by full path in lib/load-order.txt order, dependencies first,
    // so each DT_NEEDED matches by SONAME. no bundle in an editor run means the distros libvlc.so.5. returns bundle
    // dir or null -xlinka
    // lib/global.txt names libraries a sibling calls into without listing them as needed, libtheoradec for
    // libtheoraenc. loaded local libtheoraenc cant see them and it binds at load, so it failed and took libavcodec and
    // every h264 picture down with it. those load with global symbols, the order file already puts them first - xlinka
    private static string? PrepareLinux()
    {
        string? bundle = FindLinuxBundle();
        if (bundle != null)
        {
            // the bundled config keeps host fonts and adds ours for hosts with no sans font installed - xlinka
            string fonts = Path.Combine(bundle, "fonts", "fonts.conf");
            if (File.Exists(fonts))
                SetNativeEnvironment("FONTCONFIG_FILE", fonts);
            string lib = Path.Combine(bundle, "lib");
            string sharedList = Path.Combine(lib, "global.txt");
            var shared = File.Exists(sharedList)
                ? new System.Collections.Generic.HashSet<string>(File.ReadAllLines(sharedList).Select(l => l.Trim()).Where(l => l.Length > 0))
                : new System.Collections.Generic.HashSet<string>();
            int failed = 0;
            foreach (var line in File.ReadAllLines(Path.Combine(lib, "load-order.txt")))
            {
                string soname = line.Trim();
                if (soname.Length == 0)
                    continue;
                try
                {
                    nint handle = shared.Contains(soname)
                        ? LoadGlobal(Path.Combine(lib, soname))
                        : NativeLibrary.Load(Path.Combine(lib, soname));
                    if (soname == "libvlc.so.5")
                        _linuxLibvlc = handle;
                }
                catch (Exception ex)
                {
                    // usually some desktop lib the bundle expects from the system is missing. whatever depends on it
                    // is fucked, the rest still plays
                    if (++failed <= 5)
                        LumoraLogger.Warn($"LibVlcRuntime: bundled {soname} did not load: {ex.Message}");
                }
            }
            SetNativeEnvironment("VLC_PLUGIN_PATH", Path.Combine(bundle, "plugins"));
        }

        if (!_linuxResolverSet)
        {
            _linuxResolverSet = true;
            NativeLibrary.SetDllImportResolver(typeof(LibVLC).Assembly, ResolveLinux);
        }
        return bundle;
    }

    private static nint ResolveLinux(string name, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != "libvlc")
            return IntPtr.Zero;
        if (_linuxLibvlc == IntPtr.Zero && !NativeLibrary.TryLoad("libvlc.so.5", out _linuxLibvlc))
            NativeLibrary.TryLoad("libvlc.so", out _linuxLibvlc);
        return _linuxLibvlc;
    }

    // the bundles TLS lib only ever reads this one file, a Debian path, ffs. distros that keep certs elsewhere fail
    // every https video on the handshake. null when the file exists
    private const string BundledCaFile = "/etc/ssl/certs/ca-certificates.crt";
    private static readonly string[] CaDirectories =
    {
        "/etc/pki/tls/certs",
        "/etc/pki/ca-trust/extracted/pem",
        "/var/lib/ca-certificates/pem",
        "/etc/ssl/certs",
    };

    private static string? LinuxCaDirectory()
    {
        if (File.Exists(BundledCaFile))
            return null;
        foreach (var dir in CaDirectories)
        {
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any())
                return dir;
        }
        LumoraLogger.Warn($"LibVlcRuntime: no certificates found on this machine; https video will not open");
        return null;
    }

    private static string? FindLinuxBundle()
    {
        foreach (var root in CandidateRoots())
        {
            if (string.IsNullOrEmpty(root))
                continue;
            string dir = Path.Combine(root, "libvlc", "linux-x64");
            if (File.Exists(Path.Combine(dir, "lib", "load-order.txt")))
                return dir;
        }
        return null;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint DlOpenFunction([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint DlErrorFunction();

    private const int RtldLazy = 0x1;
    private const int RtldGlobal = 0x100;

    // NativeLibrary only ever loads local. dlopen is in libc from glibc 2.34, in libdl before that - xlinka
    private static nint LoadGlobal(string path)
    {
        foreach (var name in new[] { "libc.so.6", "libdl.so.2" })
        {
            if (!NativeLibrary.TryLoad(name, out var dl) || !NativeLibrary.TryGetExport(dl, "dlopen", out var open))
                continue;
            nint handle = Marshal.GetDelegateForFunctionPointer<DlOpenFunction>(open)(path, RtldLazy | RtldGlobal);
            if (handle != IntPtr.Zero)
                return handle;
            string? reason = NativeLibrary.TryGetExport(dl, "dlerror", out var error)
                ? Marshal.PtrToStringUTF8(Marshal.GetDelegateForFunctionPointer<DlErrorFunction>(error)())
                : null;
            throw new DllNotFoundException(reason ?? $"dlopen refused {path}");
        }
        return NativeLibrary.Load(path);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetEnvFunction([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int overwrite);

    // .NET's SetEnvironmentVariable only changes its own private copy on Unix, fucking useless here. libVLC reads
    // getenv so go through libc setenv
    private static void SetNativeEnvironment(string name, string value)
    {
        string library = OperatingSystem.IsMacOS() ? "/usr/lib/libSystem.B.dylib" : "libc.so.6";
        if (NativeLibrary.TryLoad(library, out var libc) && NativeLibrary.TryGetExport(libc, "setenv", out var setenv))
            Marshal.GetDelegateForFunctionPointer<SetEnvFunction>(setenv)(name, value, 1);
        else
            LumoraLogger.Warn($"LibVlcRuntime: could not set {name}; bundled plugins will not be found");
    }

    private static string?[] CandidateRoots()
    {
        string? exeDir = null;
        try { exeDir = Path.GetDirectoryName(OS.GetExecutablePath()); }
        catch (Exception ex) { LumoraLogger.Debug($"LibVlcRuntime: executable path unavailable: {ex.Message}"); }

        string? dataDir = null;
        if (!string.IsNullOrEmpty(exeDir))
        {
            try
            {
                string dataRoot = OperatingSystem.IsMacOS() ? Path.GetFullPath(Path.Combine(exeDir!, "..", "Resources")) : exeDir!;
                string pattern = OperatingSystem.IsMacOS()
                    ? $"data_*_macos_{(RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64")}" : "data_*";
                foreach (var candidate in Directory.GetDirectories(dataRoot, pattern))
                {
                    dataDir = candidate;
                    break;
                }
            }
            catch (Exception ex) { LumoraLogger.Debug($"LibVlcRuntime: no data directory beside the executable: {ex.Message}"); }
        }

        return new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(LibVlcRuntime).Assembly.Location),
            dataDir,
            exeDir,
        };
    }
}
#endif
