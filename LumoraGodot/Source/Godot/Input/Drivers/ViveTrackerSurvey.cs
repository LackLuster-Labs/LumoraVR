// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Godot;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// asks the runtime which trackers it knows and which have a role. a puck only reaches a game once it has a role, and a
// runtime without the tracker extension hands over none at all, both look the same in game so this tells them apart.
// the lookup goes through the runtimes own proc lookup so a missing function is an answer, not an engine error -xlinka
internal static partial class ViveTrackerSurvey
{
    private const int TypeTrackerPaths = 1000103000;
    private const int Success = 0;
    private const int MaxTrackers = 32;

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackerPaths
    {
        public int Type;
        public IntPtr Next;
        public ulong PersistentPath;
        public ulong RolePath;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int ProcLookup(ulong instance, [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr function);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int EnumeratePaths(ulong instance, uint capacity, out uint count, [In, Out] TrackerPaths[]? paths);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int PathToString(ulong instance, ulong path, uint capacity, out uint used, [Out] byte[] buffer);

    private static OpenXRApiExtension? _api;
    private static string _lastReport = string.Empty;

    // log = write the summary even if it matches the last one, for a calibration that just failed
    public static void Run(bool log)
    {
        try
        {
            Survey(log);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Trackers: could not ask the runtime about trackers: {ex.Message}");
        }
    }

    private static void Survey(bool log)
    {
        _api ??= new OpenXRApiExtension();
        if (!_api.IsInitialized())
            return;
        ulong instance = _api.GetInstance();
        ulong lookupAddress = _api.GetInstanceProcAddr("xrGetInstanceProcAddr");
        if (instance == 0 || lookupAddress == 0)
            return;
        var lookup = Marshal.GetDelegateForFunctionPointer<ProcLookup>((IntPtr)(long)lookupAddress);

        if (lookup(instance, "xrEnumerateViveTrackerPathsHTCX", out var enumerateAddress) != Success || enumerateAddress == IntPtr.Zero)
        {
            TrackerSupply.Offered = false;
            TrackerSupply.WithoutRole = 0;
            Report(log, "Trackers: this VR runtime doesn't offer tracker roles to games, so no tracker can reach Lumora through it");
            return;
        }
        TrackerSupply.Offered = true;

        var enumerate = Marshal.GetDelegateForFunctionPointer<EnumeratePaths>(enumerateAddress);
        int result = enumerate(instance, 0, out uint count, null);
        if (result != Success)
        {
            Report(log, $"Trackers: the runtime would not list its trackers (result {result})");
            return;
        }
        count = System.Math.Min(count, MaxTrackers);
        var paths = new TrackerPaths[count];
        for (int i = 0; i < paths.Length; i++)
            paths[i].Type = TypeTrackerPaths;
        if (count > 0)
        {
            result = enumerate(instance, count, out count, paths);
            if (result != Success)
            {
                Report(log, $"Trackers: the runtime would not list its trackers (result {result})");
                return;
            }
        }

        PathToString? toString = lookup(instance, "xrPathToString", out var toStringAddress) == Success && toStringAddress != IntPtr.Zero
            ? Marshal.GetDelegateForFunctionPointer<PathToString>(toStringAddress)
            : null;
        int withoutRole = 0;
        var parts = new List<string>();
        var models = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string device = Device(toString, instance, paths[i].PersistentPath);
            if (paths[i].RolePath == 0)
            {
                withoutRole++;
                parts.Add($"{device} (no role)");
            }
            else
            {
                string role = PathText(toString, instance, paths[i].RolePath);
                models[role] = WornNames.TrackerModel(device);
                int slash = role.LastIndexOf('/');
                parts.Add($"{device} as {(slash >= 0 ? role[(slash + 1)..] : role)}");
            }
        }
        TrackerSupply.WithoutRole = withoutRole;
        TrackerSupply.SetModels(models);

        if (count == 0)
            Report(log, "Trackers: the runtime offers tracker roles but knows no trackers right now");
        else if (withoutRole > 0)
            Report(log, $"Trackers: the runtime knows {count}, {withoutRole} without a role and those stay out of games until they get one: {string.Join(", ", parts)}");
        else
            Report(log, $"Trackers: the runtime knows {count}: {string.Join(", ", parts)}");
    }

    private static string PathText(PathToString? toString, ulong instance, ulong path)
    {
        if (toString == null || path == 0)
            return "?";
        var buffer = new byte[256];
        if (toString(instance, path, (uint)buffer.Length, out uint used, buffer) != Success || used == 0)
            return "?";
        return Encoding.UTF8.GetString(buffer, 0, (int)used - 1);
    }

    // the persistent path carries the pucks serial, kept off the log since logs get sent around
    private static string Device(PathToString? toString, ulong instance, ulong path)
    {
        string text = PathText(toString, instance, path);
        int slash = text.LastIndexOf('/');
        string last = slash >= 0 ? text[(slash + 1)..] : text;
        return Serial().Replace(last, string.Empty).TrimEnd('_', '-');
    }

    [GeneratedRegex("(LHR|lhr)-[0-9A-Fa-f]+|[0-9A-Fa-f]{8,}")]
    private static partial Regex Serial();

    private static void Report(bool log, string line)
    {
        if (!log && line == _lastReport)
            return;
        _lastReport = line;
        LumoraLogger.Log(line);
    }
}
