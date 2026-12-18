// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// the engine's worker pool runs the frame's culling and physics jobs beside every shader compile, and on an engine
// without the compile lanes they share one queue in arrival order. the pool takes half the logical cores, culling of a
// world under 4096 instances stays on the drawing thread so it never queues behind a compile, and the pool's threads
// sit at the bottom of the process so the main thread, audio and the headset's compositor always run first. an engine
// with the compile lanes keeps compiles and block encodes on capped lanes of their own, half the cores or a third after
// a headset start, so its pool keeps every core and its normal priority. all of it lands through the settings override,
// which the engine reads before its pool starts, so it holds from the next start - xlinka
internal static class WorkerLanes
{
    // set by the compile-lanes engine patch, the threads its compile lane gets
    private const string CompileLaneKey = "rendering/rendering_device/shaders/compile_lane_threads";
    private const int CullOnDrawThreadBelow = 4096;

    private static bool _vrSeen;
    private static bool _lowered;

    // the patch registers the setting with its range, a key that only came in through the override file has none, so
    // an older engine started after a newer one wrote the file still counts as one without lanes
    private static readonly Lazy<bool> Lanes = new(() =>
    {
        foreach (var entry in ProjectSettings.Singleton.GetPropertyList())
        {
            if (entry["name"].AsString() == CompileLaneKey)
                return entry["hint_string"].AsString() == "0,64,1";
        }
        return false;
    });

    public static bool EngineLanes => Lanes.Value;

    public static int PoolThreads => Math.Max(2, System.Environment.ProcessorCount / 2);

    // a start that never draws two views builds no stereo variants, 6 of a toon shader's 14 and 1.6 to 2.6 MB of its
    // memory. the file is read at the next start, so the choice follows this run: one that never had the headset on
    // leaves the next start flat, one that did builds them up front. a flat start that goes to the headset builds them
    // on its first two-view frame, behind StereoHold. it used to be machines with no headset runtime at all only,
    // LUMORA_STEREO_ON_DEMAND=0 goes back to that - xlinka
    public static void NoteMode(bool vrActive)
    {
        if (vrActive)
            _vrSeen = true;
    }

    private static readonly bool OnDemandEverywhere = System.Environment.GetEnvironmentVariable("LUMORA_STEREO_ON_DEMAND") != "0";

    private static bool DesktopOnly => !_vrSeen && !Lumora.Core.Engine.IsStandaloneHeadset && !Lumora.Core.Engine.IsMobilePlatform
        && !HeadsetDeviceMode.IsHeadset
        && (OnDemandEverywhere
            ? OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            : OperatingSystem.IsWindows() && string.IsNullOrWhiteSpace(OpenXRRuntimeReport.ActivePath) && OpenXRRuntimeReport.AvailablePaths.Count == 0)
        && (XRModeManager.Instance is not { } manager || !GodotObject.IsInstanceValid(manager) || !manager.IsVRActive);

    public static string RenderingLines()
    {
        string lines = string.Empty;
        if (!EngineLanes)
            lines += $"limits/spatial_indexer/threaded_cull_minimum_instances={CullOnDrawThreadBelow}\n";
        else if (_vrSeen || Lumora.Core.Engine.IsStandaloneHeadset)
            lines += $"rendering_device/shaders/compile_lane_threads={HeadsetLaneThreads}\n";
        if (DesktopOnly)
            lines += "rendering_device/shaders/multiview_on_demand=true\n";
        return lines;
    }

    // a headset start leaves two thirds of the cores to the frame and the runtime's compositor, the lanes take the rest
    public static int HeadsetLaneThreads => Math.Max(2, System.Environment.ProcessorCount / 3);

    public static string ThreadingLines() => EngineLanes ? string.Empty : $"worker_pool/max_threads={PoolThreads}\n";

    // one marker per pool thread, each waits a moment for the others so every thread takes exactly one, and lowers the
    // thread it lands on. the markers are let go of by Reap once they ran, main never waits on them. compile lanes in
    // the engine set their own
    private static long[]? _markers;
    private static int _threads;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> Lowered = new();

    public static void LowerPool()
    {
        if (_lowered)
            return;
        _lowered = true;
        if (EngineLanes)
        {
            int lanes = ProjectSettings.GetSetting(CompileLaneKey, 0).AsInt32();
            LumoraLogger.Log($"WorkerLanes: compiles and block encodes run on the engine's own lanes, "
                + $"{(lanes > 0 ? lanes : Math.Max(2, System.Environment.ProcessorCount / 2))} threads below the frame's of {System.Environment.ProcessorCount} logical cores");
            return;
        }
        int threads = ProjectSettings.GetSetting("threading/worker_pool/max_threads", -1).AsInt32();
        if (threads <= 0)
            threads = OS.GetProcessorCount();
        _threads = threads;
        int arrived = 0;
        var marker = Callable.From(() =>
        {
            if (LowerThisThread())
                Lowered.TryAdd(System.Environment.CurrentManagedThreadId, 0);
            Interlocked.Increment(ref arrived);
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (Volatile.Read(ref arrived) < threads && waited.ElapsedMilliseconds < 50)
                Thread.Sleep(1);
        });
        _markers = new long[threads];
        for (int i = 0; i < threads; i++)
            _markers[i] = WorkerThreadPool.AddTask(marker, true, "Worker lane priority");
    }

    // main thread, every frame till the markers are gone
    public static void Reap()
    {
        var markers = _markers;
        if (markers == null)
            return;
        foreach (long id in markers)
        {
            if (!WorkerThreadPool.IsTaskCompleted(id))
                return;
        }
        foreach (long id in markers)
            WorkerThreadPool.WaitForTaskCompletion(id);
        _markers = null;
        LumoraLogger.Log($"WorkerLanes: {Lowered.Count} of {_threads} engine workers run below the frame's threads, "
            + $"the pool holds {_threads} of {System.Environment.ProcessorCount} logical cores");
    }

    // windows: lowest in the process's class, the level other programs' normal threads run at, under the main thread,
    // the drawing thread and audio. linux and android: nice 5 for this thread alone
    private static bool LowerThisThread()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Thread.CurrentThread.Priority = ThreadPriority.Lowest;
                return true;
            }
            if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
                return Nice.Lower(5);
        }
        catch (Exception)
        {
        }
        return false;
    }

    private static class Nice
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetTid();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetPriority(int which, int who, int prio);

        private const int PrioProcess = 0;
        private static readonly GetTid? Tid;
        private static readonly SetPriority? Set;

        static Nice()
        {
            foreach (var name in new[] { "libc.so.6", "libc.so", "libc" })
            {
                if (!NativeLibrary.TryLoad(name, out var library))
                    continue;
                if (NativeLibrary.TryGetExport(library, "gettid", out var tid) && NativeLibrary.TryGetExport(library, "setpriority", out var set))
                {
                    Tid = Marshal.GetDelegateForFunctionPointer<GetTid>(tid);
                    Set = Marshal.GetDelegateForFunctionPointer<SetPriority>(set);
                    return;
                }
            }
        }

        // a thread id with the process selector names that one thread on linux
        public static bool Lower(int nice) => Tid != null && Set != null && Set(PrioProcess, Tid(), nice) == 0;
    }
}
