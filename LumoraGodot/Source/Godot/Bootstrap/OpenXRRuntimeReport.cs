// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text;

namespace Lumora.Source.Godot.Bootstrap;

// after VR fails, check the loaders runtime locations in priority order - xlinka
// reg.exe avoids a Windows-specific target framework - xlinka
public static class OpenXRRuntimeReport
{
    private const string RegistryPath = @"SOFTWARE\Khronos\OpenXR\1";
    private const string ActiveValue = "ActiveRuntime";

    public enum RuntimeKind
    {
        Unknown,
        SteamVR,
        VirtualDesktop,
        Oculus,
        WindowsMixedReality,
        Varjo,
        Monado,
        Pimax,
    }

    private static bool _cached;
    private static string? _activePath;
    private static string _activeSource = "none";
    private static List<string> _availablePaths = new();

    public static string? ActivePath { get { Load(); return _activePath; } }

    public static RuntimeKind ActiveKind => Classify(ActivePath);

    public static IReadOnlyList<string> AvailablePaths { get { Load(); return _availablePaths; } }

    // drops the cached read. the active runtime can be switched from SteamVR settings while we wait on the desktop
    // for a headset, re-reading picks that up
    public static void Invalidate() => _cached = false;

    public static string Describe(string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath))
            return "none";

        var kind = Classify(jsonPath);
        var name = kind == RuntimeKind.Unknown ? Path.GetFileNameWithoutExtension(jsonPath) : Friendly(kind);
        return File.Exists(jsonPath) ? name : name + " (missing from disk)";
    }

    public static string Friendly(RuntimeKind kind) => kind switch
    {
        RuntimeKind.SteamVR => "SteamVR",
        RuntimeKind.VirtualDesktop => "VirtualDesktopXR",
        RuntimeKind.Oculus => "Oculus / Meta",
        RuntimeKind.WindowsMixedReality => "Windows Mixed Reality",
        RuntimeKind.Varjo => "Varjo",
        RuntimeKind.Monado => "Monado",
        RuntimeKind.Pimax => "Pimax",
        _ => "unknown runtime",
    };

    public static RuntimeKind Classify(string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath))
            return RuntimeKind.Unknown;

        var p = jsonPath.Replace('/', '\\').ToLowerInvariant();
        if (p.Contains("steamxr") || p.Contains("steamvr")) return RuntimeKind.SteamVR;
        if (p.Contains("virtualdesktop")) return RuntimeKind.VirtualDesktop;
        if (p.Contains("oculus") || p.Contains("\\meta\\") || p.Contains("metaxr")) return RuntimeKind.Oculus;
        if (p.Contains("mixedreality") || p.Contains("windowsmr")) return RuntimeKind.WindowsMixedReality;
        if (p.Contains("varjo")) return RuntimeKind.Varjo;
        if (p.Contains("monado")) return RuntimeKind.Monado;
        if (p.Contains("pimax")) return RuntimeKind.Pimax;
        return RuntimeKind.Unknown;
    }

    public static bool IsInstalled(RuntimeKind kind)
    {
        foreach (var path in AvailablePaths)
        {
            if (Classify(path) == kind)
                return true;
        }
        return false;
    }

    // the loader only asks the ONE active runtime. a running SteamVR is what the user is in, Steam Link streams into
    // it and overlays and its dashboard live in it
    // so ask SteamVR first, a streaming apps own runtime grabs the headset the moment a session starts there and
    // closes SteamVR, overlays and all, fucking rude
    // point XR_RUNTIME_JSON at SteamVR for this process, the loader reads it per instance. machine setting untouched
    // and a user-set XR_RUNTIME_JSON never gets overridden -xlinka
    public static bool SteerToRunningSteamVR()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XR_RUNTIME_JSON")))
            return false;
        Load();
        if (ActiveKind == RuntimeKind.SteamVR)
            return false;
        var steamVr = _availablePaths.FirstOrDefault(p => Classify(p) == RuntimeKind.SteamVR && File.Exists(p));
        if (steamVr == null)
            return false;
        var servers = Process.GetProcessesByName("vrserver");
        bool running = servers.Length > 0;
        foreach (var process in servers)
            process.Dispose();
        if (!running)
            return false;
        Environment.SetEnvironmentVariable("XR_RUNTIME_JSON", steamVr);
        _steered = true;
        return true;
    }

    private static bool _steered;

    // SteamVR running with no headset of its own, back to the machines active runtime
    public static bool Unsteer()
    {
        if (!_steered)
            return false;
        _steered = false;
        Environment.SetEnvironmentVariable("XR_RUNTIME_JSON", null);
        return true;
    }

    public static string DiagnoseNoHeadset()
    {
        Load();

        var sb = new StringBuilder();
        if (string.IsNullOrWhiteSpace(_activePath))
        {
            sb.Append("XR: no active OpenXR runtime is registered on this machine. ");
            sb.Append(_availablePaths.Count > 0
                ? "Installed but not active: " + string.Join(", ", DescribeAll()) + ". Pick one in its own settings (SteamVR: Settings > OpenXR > Set SteamVR as OpenXR Runtime). "
                : "Install a headset runtime, or launch with --desktop to skip the check. ");
            AppendWineCaveat(sb);
            return sb.ToString().TrimEnd();
        }

        var kind = Classify(_activePath);
        sb.Append("XR: the active OpenXR runtime is ").Append(Describe(_activePath))
          .Append(", from ").Append(_activeSource)
          .Append(", and it reports no headset. ");

        bool streamingRuntime = kind == RuntimeKind.VirtualDesktop;
        bool steamInstalled = IsInstalled(RuntimeKind.SteamVR);

        if (streamingRuntime && steamInstalled)
        {
            sb.Append("That runtime only serves a Virtual Desktop session. If you are streaming over ")
              .Append("Steam Link, or on a headset SteamVR drives, SteamVR has to be the active runtime: ")
              .Append("SteamVR > Settings > OpenXR > Set SteamVR as OpenXR Runtime. ");
        }
        else if (kind == RuntimeKind.SteamVR)
        {
            sb.Append("SteamVR is active, so the headset has to be connected to SteamVR before the game ")
              .Append("starts, or connect it now - VR is entered automatically when one appears. ");
        }
        else if (kind == RuntimeKind.Pimax)
        {
            sb.Append("Pimax's runtime is active, so Pimax Play has to be running with the headset on before the game ")
              .Append("starts, or connect it now - VR is entered automatically when one appears. ");
        }

        if (_availablePaths.Count > 1)
            sb.Append("Installed runtimes: ").Append(string.Join(", ", DescribeAll())).Append(". ");

        AppendWineCaveat(sb);
        return sb.ToString().TrimEnd();
    }

    // WHAT WE READ IS THE PREFIX, NOT THE MACHINE
    // under Proton the loader gets its runtime through XR_RUNTIME_JSON so an empty registry here means fuck all -xlinka
    private static void AppendWineCaveat(StringBuilder sb)
    {
        if (!Lumora.Core.WinePlatform.IsWine)
            return;

        sb.Append("Note: running under ").Append(Lumora.Core.WinePlatform.Describe())
          .Append(", so the runtime list above is the prefix's and not the host's. On Linux the runtime ")
          .Append("normally arrives through the XR_RUNTIME_JSON environment variable")
          .Append(_activeSource == "the XR_RUNTIME_JSON environment variable" ? ", which is where this one came from." : ", which is not set here.");
    }

    private static IEnumerable<string> DescribeAll()
    {
        foreach (var path in _availablePaths)
            yield return Describe(path);
    }

    // on means enabled on this machine, blocked means its disable variable is set in this game, which
    // --block-xr-layers does before the loader looks, loaded means its library is in this process now
    public readonly record struct ApiLayer(string Name, string Description, string Manifest, bool On, bool Blocked, string Library, bool Loaded)
    {
        public bool Kept => On && !Blocked;
    }

    // implicit API layers load into every OpenXR app unasked, one that breaks the action calls kills every controller.
    // both hives as the loader reads them, a nonzero value or the layer's own disable variable switches one off.
    // spawns reg.exe, keep it off the frame - xlinka
    public static IReadOnlyList<ApiLayer> ImplicitLayers()
    {
        var layers = new List<ApiLayer>();
        if (!OperatingSystem.IsWindows())
            return layers;

        foreach (var hive in new[] { "HKLM", "HKCU" })
        {
            var output = RunReg($"query \"{hive}\\{RegistryPath}\\ApiLayers\\Implicit\"");
            if (output == null)
                continue;
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                int type = trimmed.IndexOf("    REG_DWORD", StringComparison.Ordinal);
                if (type <= 0)
                    continue;
                string manifest = trimmed.Substring(0, type).Trim();
                string data = trimmed.Substring(type + "    REG_DWORD".Length).Trim();
                bool on = data == "0x0" || data == "0";
                var (name, description, disableVariable, library) = ReadLayerManifest(manifest);
                bool blocked = on && !string.IsNullOrEmpty(disableVariable)
                    && Environment.GetEnvironmentVariable(disableVariable) != null;
                layers.Add(new ApiLayer(name, description, manifest, on, blocked, library, IsLoaded(library)));
            }
        }
        return layers;
    }

    public static string DescribeLayers(IReadOnlyList<ApiLayer> layers)
    {
        if (layers.Count == 0)
            return "none registered";
        var parts = new List<string>(layers.Count);
        foreach (var layer in layers)
        {
            string about = string.IsNullOrWhiteSpace(layer.Description) ? string.Empty : $" ({layer.Description})";
            string state = !layer.On ? "off on this machine" : layer.Blocked ? "blocked in the game" : "kept";
            string loaded = layer.Loaded ? ", loaded in the game" : string.Empty;
            parts.Add($"{layer.Name}{about} {state}{loaded}, {layer.Manifest}");
        }
        return string.Join("; ", parts);
    }

    // the name a player finds in a settings list, the description when it is short enough to read in a notice
    public static string ShortName(ApiLayer layer)
        => !string.IsNullOrWhiteSpace(layer.Description) && layer.Description.Length <= 48 ? layer.Description : layer.Name;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    private static extern IntPtr GetModuleHandle(string name);

    private static bool IsLoaded(string library)
    {
        if (string.IsNullOrEmpty(library) || !OperatingSystem.IsWindows())
            return false;
        try { return GetModuleHandle(Path.GetFileName(library)) != IntPtr.Zero; }
        catch { return false; }
    }

    private static (string Name, string Description, string? DisableVariable, string Library) ReadLayerManifest(string manifest)
    {
        string fallback = Path.GetFileNameWithoutExtension(manifest);
        try
        {
            if (!File.Exists(manifest))
                return (fallback + " (manifest missing)", string.Empty, null, string.Empty);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            if (!doc.RootElement.TryGetProperty("api_layer", out var layer))
                return (fallback, string.Empty, null, string.Empty);
            string name = layer.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String
                ? n.GetString() ?? fallback : fallback;
            string description = layer.TryGetProperty("description", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.String
                ? d.GetString() ?? string.Empty : string.Empty;
            string? disable = layer.TryGetProperty("disable_environment", out var e) && e.ValueKind == System.Text.Json.JsonValueKind.String
                ? e.GetString() : null;
            string library = layer.TryGetProperty("library_path", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.String
                ? l.GetString() ?? string.Empty : string.Empty;
            return (name, description.Trim(), disable, library);
        }
        catch
        {
            return (fallback, string.Empty, null, string.Empty);
        }
    }

    private static void Load()
    {
        if (_cached)
            return;
        _cached = true;

        _activePath = null;
        _activeSource = "none";
        _availablePaths = new List<string>();

        if (!OperatingSystem.IsWindows())
            return;

        var env = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
        if (!string.IsNullOrWhiteSpace(env))
        {
            _activePath = env.Trim();
            _activeSource = "the XR_RUNTIME_JSON environment variable";
            return;
        }

        foreach (var hive in new[] { "HKCU", "HKLM" })
        {
            var value = QueryValue($@"{hive}\{RegistryPath}", ActiveValue);
            if (string.IsNullOrWhiteSpace(value))
                continue;
            _activePath = value;
            _activeSource = hive == "HKCU" ? "the per-user registry" : "the machine registry";
            break;
        }

        foreach (var hive in new[] { "HKLM", "HKCU" })
        {
            foreach (var name in QueryValueNames($@"{hive}\{RegistryPath}\AvailableRuntimes"))
            {
                if (!_availablePaths.Contains(name, StringComparer.OrdinalIgnoreCase))
                    _availablePaths.Add(name);
            }
        }
    }

    private static string? QueryValue(string key, string valueName)
    {
        var output = RunReg($"query \"{key}\" /v {valueName}");
        if (output == null)
            return null;

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith(valueName, StringComparison.OrdinalIgnoreCase))
                continue;
            // NAME    REG_SZ    value, split on the type token so a value with spaces survives.
            int type = trimmed.IndexOf("REG_", StringComparison.Ordinal);
            if (type < 0)
                continue;
            int space = trimmed.IndexOf(' ', type);
            if (space < 0)
                continue;
            var value = trimmed.Substring(space + 1).Trim();
            if (value.Length > 0)
                return value;
        }
        return null;
    }

    private static IEnumerable<string> QueryValueNames(string key)
    {
        var output = RunReg($"query \"{key}\"");
        if (output == null)
            yield break;

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            int type = trimmed.IndexOf("    REG_", StringComparison.Ordinal);
            if (type <= 0)
                continue;
            var name = trimmed.Substring(0, type).Trim();
            if (name.Length > 0)
                yield return name;
        }
    }

    private static string? RunReg(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var process = Process.Start(psi);
            if (process == null)
                return null;

            var stdout = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(4000))
                return null;
            return process.ExitCode == 0 ? stdout : null;
        }
        catch
        {
            return null;
        }
    }
}
