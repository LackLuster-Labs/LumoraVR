// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Lumora.Source.Godot.Bootstrap;

// probe on a worker because a failed Godot Initialize can stall main for 30-50 ms - xlinka
// use the OpenXR loader handshake against the runtime library - xlinka
internal static class OpenXRHeadsetProbe
{
    public enum Answer
    {
        // the probe couldnt ask, the caller falls back to godots Initialize()
        Unknown,
        NoServer,
        NoHeadset,
        Headset,
    }

    private static readonly string[] VrServerProcessNames =
    {
        "vrserver",                  // SteamVR, including everything Steam Link streams into
        "vrmonitor",
        "VirtualDesktop.Streamer",
        "OVRServer_x64",             // Oculus / Meta PC runtime
        "monado-service",
    };

    private const int XrSuccess = 0;
    private const int XrTypeInstanceCreateInfo = 3;
    private const int XrTypeSystemGetInfo = 4;
    private const int XrFormFactorHeadMountedDisplay = 1;
    private const int LoaderInfoStruct = 1;
    private const int RuntimeRequestStruct = 3;
    private const ulong ApiVersion10 = 1UL << 48;
    private const ulong ApiVersionMax = (1UL << 48) | (0x3ffUL << 32) | 0xfff;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int NegotiateFn(IntPtr loaderInfo, IntPtr runtimeRequest);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int GetProcAddrFn(IntPtr instance, [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr function);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateInstanceFn(IntPtr createInfo, out IntPtr instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int GetSystemFn(IntPtr instance, IntPtr getInfo, out ulong systemId);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int DestroyInstanceFn(IntPtr instance);

    // a runtime library stays loaded once asked, godots loader picks the same module up later and unloading one some
    // runtimes still have threads in is asking for a crash
    private static readonly Dictionary<string, GetProcAddrFn?> _runtimes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _lock = new();

    // worker thread. skipServerCheck = a headset build or a prefix, where the process list cant tell
    public static Answer Ask(IReadOnlyList<string> runtimeJsons, bool skipServerCheck)
    {
        if (!skipServerCheck && !AnyVrServerRunning(runtimeJsons))
            return Answer.NoServer;
        if (!OperatingSystem.IsWindows() || runtimeJsons.Count == 0)
            return Answer.Unknown;

        bool unknown = false;
        foreach (var json in runtimeJsons)
        {
            var answer = AskRuntime(json);
            if (answer == Answer.Headset)
                return Answer.Headset;
            if (answer == Answer.Unknown)
                unknown = true;
        }
        return unknown ? Answer.Unknown : Answer.NoHeadset;
    }

    // one process list instead of one per name, each GetProcessesByName walks every process on the machine
    private static bool AnyVrServerRunning(IReadOnlyList<string> runtimeJsons)
    {
        Process[] all;
        try { all = Process.GetProcesses(); }
        catch { return true; }
        try
        {
            foreach (var process in all)
            {
                string name;
                try { name = process.ProcessName; }
                catch { continue; }
                // pi_server can stay up after Pimax Play closes. only wake the Pimax runtime for it
                if (name.Equals("pi_server", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("PimaxClient", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string json in runtimeJsons)
                        if (OpenXRRuntimeReport.Classify(json) == OpenXRRuntimeReport.RuntimeKind.Pimax)
                            return true;
                }
                foreach (var wanted in VrServerProcessNames)
                {
                    if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }
        finally
        {
            foreach (var process in all)
                process.Dispose();
        }
    }

    private static Answer AskRuntime(string jsonPath)
    {
        GetProcAddrFn? getProcAddr;
        lock (_lock)
        {
            if (!_runtimes.TryGetValue(jsonPath, out getProcAddr))
            {
                getProcAddr = Negotiate(jsonPath);
                _runtimes[jsonPath] = getProcAddr;
            }
        }
        if (getProcAddr == null)
            return Answer.Unknown;

        try
        {
            if (getProcAddr(IntPtr.Zero, "xrCreateInstance", out var createPtr) != XrSuccess || createPtr == IntPtr.Zero)
                return Answer.Unknown;
            var create = Marshal.GetDelegateForFunctionPointer<CreateInstanceFn>(createPtr);

            IntPtr info = Marshal.AllocHGlobal(328);
            IntPtr instance;
            int created;
            try
            {
                Zero(info, 328);
                Marshal.WriteInt32(info, 0, XrTypeInstanceCreateInfo);
                WriteName(info, 24, "Lumora");
                Marshal.WriteInt32(info, 24 + 128, 1);
                WriteName(info, 24 + 132, "Lumora");
                Marshal.WriteInt32(info, 24 + 260, 1);
                Marshal.WriteInt64(info, 24 + 264, (long)ApiVersion10);
                created = create(info, out instance);
            }
            finally
            {
                Marshal.FreeHGlobal(info);
            }
            if (created != XrSuccess || instance == IntPtr.Zero)
                return Answer.Unknown;

            try
            {
                if (getProcAddr(instance, "xrGetSystem", out var systemPtr) != XrSuccess || systemPtr == IntPtr.Zero)
                    return Answer.Unknown;
                var getSystem = Marshal.GetDelegateForFunctionPointer<GetSystemFn>(systemPtr);
                IntPtr getInfo = Marshal.AllocHGlobal(24);
                try
                {
                    Zero(getInfo, 24);
                    Marshal.WriteInt32(getInfo, 0, XrTypeSystemGetInfo);
                    Marshal.WriteInt32(getInfo, 16, XrFormFactorHeadMountedDisplay);
                    // anything but success here is no headset now, form factor unavailable or not yet set up
                    return getSystem(instance, getInfo, out _) == XrSuccess ? Answer.Headset : Answer.NoHeadset;
                }
                finally
                {
                    Marshal.FreeHGlobal(getInfo);
                }
            }
            finally
            {
                if (getProcAddr(instance, "xrDestroyInstance", out var destroyPtr) == XrSuccess && destroyPtr != IntPtr.Zero)
                    Marshal.GetDelegateForFunctionPointer<DestroyInstanceFn>(destroyPtr)(instance);
            }
        }
        catch
        {
            return Answer.Unknown;
        }
    }

    private static GetProcAddrFn? Negotiate(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath))
                return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var runtime = doc.RootElement.GetProperty("runtime");
            var library = runtime.GetProperty("library_path").GetString();
            if (string.IsNullOrWhiteSpace(library))
                return null;
            if (!Path.IsPathRooted(library))
                library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(jsonPath) ?? "", library));
            string negotiateName = "xrNegotiateLoaderRuntimeInterface";
            if (runtime.TryGetProperty("functions", out var functions)
                && functions.TryGetProperty(negotiateName, out var renamed) && renamed.GetString() is { Length: > 0 } other)
                negotiateName = other;

            var module = NativeLibrary.Load(library);
            if (!NativeLibrary.TryGetExport(module, negotiateName, out var negotiatePtr))
                return null;
            var negotiate = Marshal.GetDelegateForFunctionPointer<NegotiateFn>(negotiatePtr);

            IntPtr loaderInfo = Marshal.AllocHGlobal(40);
            IntPtr request = Marshal.AllocHGlobal(40);
            try
            {
                Zero(loaderInfo, 40);
                Marshal.WriteInt32(loaderInfo, 0, LoaderInfoStruct);
                Marshal.WriteInt32(loaderInfo, 4, 1);
                Marshal.WriteInt64(loaderInfo, 8, 40);
                Marshal.WriteInt32(loaderInfo, 16, 1);
                Marshal.WriteInt32(loaderInfo, 20, 1);
                Marshal.WriteInt64(loaderInfo, 24, (long)ApiVersion10);
                Marshal.WriteInt64(loaderInfo, 32, (long)ApiVersionMax);

                Zero(request, 40);
                Marshal.WriteInt32(request, 0, RuntimeRequestStruct);
                Marshal.WriteInt32(request, 4, 1);
                Marshal.WriteInt64(request, 8, 40);
                if (negotiate(loaderInfo, request) != XrSuccess)
                    return null;
                var getProcAddr = Marshal.ReadIntPtr(request, 32);
                return getProcAddr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<GetProcAddrFn>(getProcAddr);
            }
            finally
            {
                Marshal.FreeHGlobal(loaderInfo);
                Marshal.FreeHGlobal(request);
            }
        }
        catch
        {
            return null;
        }
    }

    private static void Zero(IntPtr at, int bytes)
    {
        for (int i = 0; i < bytes; i += 8)
            Marshal.WriteInt64(at, i, 0);
    }

    private static void WriteName(IntPtr at, int offset, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        int count = Math.Min(bytes.Length, 127);
        for (int i = 0; i < count; i++)
            Marshal.WriteByte(at, offset + i, bytes[i]);
    }
}
