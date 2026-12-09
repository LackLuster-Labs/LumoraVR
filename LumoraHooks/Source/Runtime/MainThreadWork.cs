// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// budgets upload bytes as well as time since GPU copies can run after the handoff returns. pictures go first
// with PictureFloorBytes kept for them, builds keep BuildFloorMs and at least one a frame, then they share the
// rest - xlinka
public static class MainThreadWork
{
    private const double BudgetMs = 4.0;
    private const long ByteBudget = 32L * 1024 * 1024;
    private const double SlowMs = 100.0;
    private const long PictureFloorBytes = 8L * 1024 * 1024;
    private const double PictureFloorMs = 1.5;
    private const double BuildFloorMs = 1.0;

    private readonly record struct Item(string Label, Action Work, long Bytes);

    private static readonly ConcurrentQueue<Item> _builds = new();
    private static readonly ConcurrentQueue<Item> _pictures = new();
    private static int _attached;

    public static int Pending => _builds.Count + _pictures.Count;

    // last drain for the frame readouts, run time, item count, slowest item
    public static double LastDrainMs { get; private set; }
    public static int LastDrainItems { get; private set; }
    public static string LastSlowest { get; private set; } = string.Empty;
    public static double LastSlowestMs { get; private set; }

    // any thread
    public static void Post(string label, Action work, long bytes = 0) => Enqueue(_builds, new Item(label, work, bytes));

    // texture upload, bytes is what it copies to the GPU. any thread
    public static void PostPicture(string label, Action work, long bytes) => Enqueue(_pictures, new Item(label, work, bytes));

    private static void Enqueue(ConcurrentQueue<Item> lane, Item item)
    {
        lane.Enqueue(item);
        if (Volatile.Read(ref _attached) == 0 && Interlocked.CompareExchange(ref _attached, 1, 0) == 0)
            Callable.From(Attach).CallDeferred();
    }

    private static void Attach()
    {
        if (global::Godot.Engine.GetMainLoop() is SceneTree tree)
            tree.ProcessFrame += Drain;
        else
            Volatile.Write(ref _attached, 0);
        Drain();
    }

    private static void Drain()
    {
        using var frameStage = Lumora.Core.Logging.MainThreadWatch.Enter("queued uploads and builds");
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("MainThreadWork");
        LastDrainItems = 0;
        LastSlowestMs = 0;
        if (_pictures.IsEmpty && _builds.IsEmpty)
        {
            LastDrainMs = 0;
            return;
        }
        // queued renderer work runs inside the first upload otherwise and the upload takes the blame for it
        RendererQueueProbe.Flush("the uploads");
        long started = Stopwatch.GetTimestamp();
        long bytes = 0;

        long pictureBytes = 0;
        bool first = true;
        while (_pictures.TryPeek(out var next))
        {
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            bool floor = pictureBytes + next.Bytes <= PictureFloorBytes && ms < PictureFloorMs;
            if (!first && !floor && !Shared(started, bytes + next.Bytes))
                break;
            if (!_pictures.TryDequeue(out var item))
                break;
            first = false;
            pictureBytes += item.Bytes;
            bytes += item.Bytes;
            Run(item, _pictures);
        }

        long buildsStarted = Stopwatch.GetTimestamp();
        first = true;
        while (_builds.TryPeek(out var next))
        {
            bool floor = Stopwatch.GetElapsedTime(buildsStarted).TotalMilliseconds < BuildFloorMs && bytes + next.Bytes <= ByteBudget;
            if (!first && !floor && !Shared(started, bytes + next.Bytes))
                break;
            if (!_builds.TryDequeue(out var item))
                break;
            first = false;
            bytes += item.Bytes;
            Run(item, _builds);
        }
        LastDrainMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Lumora.Core.Engine.ChargeLoad(started);
    }

    // also bounded by the frame's shared load allowance, this takes what the worlds left
    // with the view running ahead that allowance only opens once per world frame, so each view frame gets its own -xlinka
    private static bool Shared(long started, long bytes)
    {
        if (Lumora.Core.FrameDecoupler.ViewAhead)
            return Stopwatch.GetElapsedTime(started).TotalMilliseconds < BudgetMs && bytes <= ByteBudget;
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds < BudgetMs && bytes <= ByteBudget
            && !Lumora.Core.Engine.LoadAllowanceSpent(started, Lumora.Core.Engine.LoadShareAll);
    }

    // a collection stops the main thread inside whatever item it is in and that item takes the blame, so a slow one
    // says how much of it was the collector -xlinka
    private static void Run(Item item, ConcurrentQueue<Item> lane)
    {
        using var frameStage = Lumora.Core.Logging.MainThreadWatch.Enter(item.Label);
        long pauseBefore = GC.GetTotalPauseDuration().Ticks;
        long itemStarted = Stopwatch.GetTimestamp();
        try
        {
            item.Work();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"MainThreadWork: {item.Label} threw: {ex}");
        }
        double ms = Stopwatch.GetElapsedTime(itemStarted).TotalMilliseconds;
        double paused = 0.0;
        if (ms >= 1.0)
            paused = System.Math.Clamp((GC.GetTotalPauseDuration().Ticks - pauseBefore) / (double)TimeSpan.TicksPerMillisecond, 0.0, ms);
        ms -= paused;
        LastDrainItems++;
        if (ms > LastSlowestMs)
        {
            LastSlowestMs = ms;
            LastSlowest = item.Label;
        }
        if (ms >= SlowMs)
            LumoraLogger.Warn($"MainThreadWork: {item.Label} took {ms:0} ms on the main thread ({lane.Count} waiting)"
                            + (paused >= 1.0 ? $", the collector stopped it {paused:0} ms more" : ""));
    }
}
