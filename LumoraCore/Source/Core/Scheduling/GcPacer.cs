// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime;
using System.Threading;

namespace Lumora.Core;

// collect young allocations between frames to limit copying pauses during large loads - xlinka
public static class GcPacer
{
    public const long BudgetBytes = 4L * 1024 * 1024;

    public const long SteadyBudgetBytes = 16L * 1024 * 1024;

    private static long _allocatedAt = -1;
    private static int _youngSeen = -1;

    // ONE COLLECTION THAT GIVES MEMORY BACK, ONCE A WORLD HAS ARRIVED. -xlinka
    private const long QuietMs = 1500;

    private static int _arrivalPending;
    private static long _arrivalAllocatedAt;
    private static long _quietSince = -1;
    private static int _arrivalsRunning;

    private static long ArrivalWorthSettling => Engine.UseConstrainedResources ? 128L << 20 : 512L << 20;

    public static void WorldArriving()
    {
        if (!GcCollectionHistory.IsAvailable)
            return;
        if (Interlocked.Exchange(ref _arrivalPending, 1) == 0)
            Volatile.Write(ref _arrivalAllocatedAt, GC.GetTotalAllocatedBytes(false));
        Volatile.Write(ref _quietSince, -1);
    }

    // an import is never quiet while it runs. it reads its whole file with nothing loading first, and that quiet spell
    // used to spend the one collection before any garbage was made - xlinka
    public static ArrivalScope Arriving()
    {
        if (!GcCollectionHistory.IsAvailable)
            return default;
        WorldArriving();
        Interlocked.Increment(ref _arrivalsRunning);
        return new ArrivalScope(true);
    }

    public readonly struct ArrivalScope : IDisposable
    {
        private readonly bool _held;

        internal ArrivalScope(bool held) => _held = held;

        public void Dispose()
        {
            if (_held)
                Interlocked.Decrement(ref _arrivalsRunning);
        }
    }

    private static void SettleAfterArrival()
    {
        var manager = Engine.Current?.WorldManager;
        if (Volatile.Read(ref _arrivalsRunning) > 0 || Assets.Asset.LoadingCount > 0 || Assets.VariantWorkers.Busy
            || (manager != null && manager.AnyWorldLoading()))
        {
            _quietSince = -1;
            return;
        }
        long now = Environment.TickCount64;
        if (_quietSince < 0)
        {
            _quietSince = now;
            return;
        }
        if (now - _quietSince < QuietMs)
            return;

        Volatile.Write(ref _arrivalPending, 0);
        _quietSince = -1;
        if (GC.GetTotalAllocatedBytes(false) - Volatile.Read(ref _arrivalAllocatedAt) < ArrivalWorthSettling)
            return;
        var info = GC.GetGCMemoryInfo();

        // background because a compacting pass stops the frame for a fucking 400 ms on a crowds heap at every avatar import -xlinka
        StartLooking();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: false);
        long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000 / System.Diagnostics.Stopwatch.Frequency;
        Logging.Logger.Log($"GcPacer: a world arrived; a background collection started in {ms} ms ({info.TotalCommittedBytes >> 20} MB held)");
    }

    // freed objects can leave committed regions behind
    // request spaced background collections while idle rather than a long compacting pause - xlinka
    private const long GiveBackAfterCloseMs = 7000;
    private const long GiveBackWaitMs = 10000;
    private const long GiveBackSpacingMs = 60000;
    private const long GiveBackStepMs = 2000;
    private const int GiveBackSteps = 16;

    private static long GiveBackWorth => Engine.UseConstrainedResources ? 256L << 20 : 1024L << 20;

    // spare under this is what a running heap keeps anyway, more steps would only cost collections
    private static long GiveBackDone => Engine.UseConstrainedResources ? 64L << 20 : 128L << 20;

    private enum GiveBack
    {
        None,
        WorldClosed,
        Collecting,
        Stepping,
    }

    private static int _stepsLeft;
    private static long _nextStepAt;
    private static long _stepsFrom;

    // each pass is a full background collection, stops of a few ms on a small heap and of 660 ms each on a 7 GB one.
    // a pass waits for the one before it to finish, and two passes in a row that hand nothing back end the steps
    // -xlinka
    private const long StepGainBytes = 32L << 20;
    private static long _stepIndex = -1;
    private static int _stepFull;
    private static long _stepCommitted;
    private static int _flatPasses;

    private static int _giveBack;
    private static long _giveBackDue;
    private static long _giveBackSeen;
    private static long _gaveBackAt = -GiveBackSpacingMs;

    // past the time a released asset lingers, until then it's still in use
    public static void WorldClosed()
    {
        if (!GcCollectionHistory.IsAvailable)
            return;
        Volatile.Write(ref _giveBackDue, Environment.TickCount64 + GiveBackAfterCloseMs);
        Volatile.Write(ref _giveBack, (int)GiveBack.WorldClosed);
    }

    private static void StartLooking()
    {
        _giveBackSeen = GC.GetGCMemoryInfo(GCKind.Background).Index;
        _giveBackDue = Environment.TickCount64 + GiveBackWaitMs;
        Volatile.Write(ref _giveBack, (int)GiveBack.Collecting);
    }

    private static void GiveBackWhenDue(GiveBack stage)
    {
        var manager = Engine.Current?.WorldManager;
        if (Assets.Asset.LoadingCount > 0 || (manager != null && manager.AnyWorldLoading()))
            return;
        long now = Environment.TickCount64;
        if (stage == GiveBack.WorldClosed)
        {
            if (now < Volatile.Read(ref _giveBackDue))
                return;
            StartLooking();
            GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: false);
            return;
        }
        if (stage == GiveBack.Stepping)
        {
            StepGiveBack(now);
            return;
        }
        // only the started collection's info shows what's free, the last young one can't
        if (GC.GetGCMemoryInfo(GCKind.Background).Index == _giveBackSeen && now < _giveBackDue)
            return;
        Volatile.Write(ref _giveBack, (int)GiveBack.None);

        var info = GC.GetGCMemoryInfo();
        long inUse = info.HeapSizeBytes - info.FragmentedBytes;
        long spare = info.TotalCommittedBytes - inUse;
        if (spare < GiveBackWorth || now - _gaveBackAt < GiveBackSpacingMs)
            return;
        if (NoBackgroundCollection)
        {
            // no background collection there so every step would stop the game, one pass it is. the stop grows with what it
            // moves so only when it gets at least twice the live heap back -xlinka
            if (spare < 2 * inUse)
                return;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000 / System.Diagnostics.Stopwatch.Frequency;
            _gaveBackAt = Environment.TickCount64;
            var after = GC.GetGCMemoryInfo();
            Logging.Logger.Log($"GcPacer: gave memory back in {ms} ms: committed {info.TotalCommittedBytes >> 20} MB -> {after.TotalCommittedBytes >> 20} MB, {inUse >> 20} MB in use");
            return;
        }
        _gaveBackAt = now;
        _stepsLeft = GiveBackSteps;
        _nextStepAt = now + GiveBackStepMs;
        _stepsFrom = info.TotalCommittedBytes;
        _stepIndex = -1;
        _stepCommitted = info.TotalCommittedBytes;
        _flatPasses = 0;
        Volatile.Write(ref _giveBack, (int)GiveBack.Stepping);
    }

    // ONE COMPACTION NOBODY SEES
    // a heavy load leaves the large object heap holding a gigabyte or more around a few long-lived arrays made during it,
    // and background passes can't move them. a compacting collection hands it all back but stops the game for a quarter
    // second (0.23-0.33 s on a heavy world, private 0.8-1.6 GB lower after it), so once the give-back ends with that much
    // still unused it waits for a moment nobody can see: the window unfocused or minimised, or with a headset on, the
    // headset not showing the game. the desktop window doesn't count while a headset is on. a host with people in its
    // world waits too, the stop would freeze the world for them -xlinka
    private static int _compactOutOfView;

    public static bool InView(bool headsetOn, bool headsetShowing, bool windowFocused, bool windowMinimised)
        => headsetOn ? headsetShowing : windowFocused && !windowMinimised;

    // main thread, every display frame, with what the player can see right now
    public static void ViewFrame(bool headsetOn, bool headsetShowing, bool windowFocused, bool windowMinimised)
    {
        if (Volatile.Read(ref _compactOutOfView) == 0 || InView(headsetOn, headsetShowing, windowFocused, windowMinimised))
            return;
        var manager = Engine.Current?.WorldManager;
        if (Assets.Asset.LoadingCount > 0 || (manager != null && (manager.AnyWorldLoading() || manager.HostsOthers()))
            || (GiveBack)Volatile.Read(ref _giveBack) != GiveBack.None)
            return;
        Volatile.Write(ref _compactOutOfView, 0);
        var info = GC.GetGCMemoryInfo();
        long inUse = info.HeapSizeBytes - info.FragmentedBytes;
        if (info.TotalCommittedBytes - inUse < GiveBackWorth)
            return;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000 / System.Diagnostics.Stopwatch.Frequency;
        var after = GC.GetGCMemoryInfo();
        Logging.Logger.Log($"GcPacer: compacted out of view in {ms} ms (headset {(headsetOn ? headsetShowing ? "showing" : "not showing" : "off")}, window {(windowMinimised ? "minimised" : windowFocused ? "focused" : "unfocused")}): committed {info.TotalCommittedBytes >> 20} MB -> {after.TotalCommittedBytes >> 20} MB, {inUse >> 20} MB in use");
    }

    private static void StepGiveBack(long now)
    {
        if (now < _nextStepAt)
            return;
        // the last pass still running, stacking another on it only makes the stops longer
        if (_stepIndex >= 0 && GC.GetGCMemoryInfo(GCKind.Background).Index == _stepIndex && GC.CollectionCount(2) == _stepFull)
        {
            _nextStepAt = now + GiveBackStepMs;
            return;
        }
        var info = GC.GetGCMemoryInfo();
        long spare = info.TotalCommittedBytes - (info.HeapSizeBytes - info.FragmentedBytes);
        if (_stepIndex >= 0)
            _flatPasses = _stepCommitted - info.TotalCommittedBytes >= StepGainBytes ? 0 : _flatPasses + 1;
        _stepCommitted = info.TotalCommittedBytes;
        if (spare < GiveBackDone || _stepsLeft <= 0 || _flatPasses >= 2 || NearMemoryLimit())
        {
            Volatile.Write(ref _giveBack, (int)GiveBack.None);
            Logging.Logger.Log($"GcPacer: gave memory back in {GiveBackSteps - _stepsLeft} background passes: committed {_stepsFrom >> 20} MB -> {info.TotalCommittedBytes >> 20} MB, {(info.HeapSizeBytes - info.FragmentedBytes) >> 20} MB in use");
            if (spare >= GiveBackWorth)
                Volatile.Write(ref _compactOutOfView, 1);
            return;
        }
        _stepsLeft--;
        _nextStepAt = now + GiveBackStepMs;
        _stepIndex = GC.GetGCMemoryInfo(GCKind.Background).Index;
        _stepFull = GC.CollectionCount(2);
        // on the pacer's thread like a sweep, the frame only eats the collection's two short pauses
        Volatile.Write(ref _sweepDue, 1);
        RequestYoungCollection();
    }

    public static void EndFrame()
    {
        if (!GcCollectionHistory.IsAvailable)
            return;
        // only a world or an import arms the settle. arming on every picture and mesh load would start a full
        // collection
        // plus its give-back passes in every quiet spell after one -xlinka
        bool loading = Assets.Asset.LoadingCount > 0;
        if (Volatile.Read(ref _arrivalPending) != 0)
            SettleAfterArrival();
        // texture ladders start once loads go quiet and drop gigabytes of large buffers, so the sweeps go on with
        // them. background passes only, the young budget still follows loads alone - xlinka
        Sweep(loading || Assets.VariantWorkers.Busy);
        var giveBack = (GiveBack)Volatile.Read(ref _giveBack);
        if (giveBack != GiveBack.None)
            GiveBackWhenDue(giveBack);

        long allocated = GC.GetTotalAllocatedBytes(false);
        int young = GC.CollectionCount(0);
        // first frame or the runtime collected on its own since the last check, count from here
        if (_allocatedAt < 0 || young != _youngSeen)
        {
            if (_allocatedAt < 0)
                KeepFullCollectionsInBackground();
            else
                LearnSmallShare(allocated - _youngFrom);
            _youngFrom = allocated;
            _allocatedAt = allocated;
            _youngSeen = young;
            return;
        }
        long budget = Volatile.Read(ref _arrivalPending) != 0 || Assets.Asset.LoadingCount > 0 ? BudgetBytes : SteadyBudgetBytes;
        if (allocated - _allocatedAt < budget / _smallShare)
            return;
        // a young collection can escalate to full so wait for it on a worker rather than the frame thread - xlinka
        _allocatedAt = allocated;
        if (NearMemoryLimit() || Environment.TickCount64 < Volatile.Read(ref _resumeYoungAt))
            return;
        RequestYoungCollection();
    }

    // THE YOUNG BUDGET IS SMALL OBJECTS ONLY. -xlinka
    // the runtime only counts every byte made, and a load that churns large arrays asked for a young collection every
    // few megabytes of them, hundreds of stops a minute that found gen 0 near empty. large arrays never go in gen 0,
    // so what the last young collection found there against what was made since the one before is the small share,
    // and the budget is held to that many small bytes - xlinka
    private const double FewestSmall = 1.0 / 64;
    private static double _smallShare = 1.0;
    private static long _youngIndexSeen = -1;
    private static long _youngFrom;

    private static void LearnSmallShare(long made)
    {
        var info = GC.GetGCMemoryInfo(GCKind.Ephemeral);
        if (info.Index == _youngIndexSeen)
            return;
        _youngIndexSeen = info.Index;
        if (made < 1L << 20)
            return;
        double share = System.Math.Clamp((double)info.GenerationInfo[0].SizeBeforeBytes / made, FewestSmall, 1.0);
        _smallShare = (_smallShare + share) * 0.5;
    }

    // NO FULL COLLECTION THAT STOPS THE GAME, UNLESS MEMORY IS RUNNING OUT. -xlinka
    private static void KeepFullCollectionsInBackground()
    {
        try
        {
            if (GCSettings.LatencyMode is GCLatencyMode.Interactive or GCLatencyMode.Batch)
                GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        }
        catch (Exception)
        {
        }
    }

    // near the memory limit the runtime turns a young collection into a full blocking one and stops every bloody
    // thread
    // past the limit the runtime picks when. read from the last collection so only when one is due -xlinka
    private static bool NearMemoryLimit()
    {
        var info = GC.GetGCMemoryInfo();
        long threshold = info.HighMemoryLoadThresholdBytes;
        return threshold > 0 && info.MemoryLoadBytes >= threshold - threshold / 32;
    }

    // loading discards large arrays that young collections cannot reclaim so request periodic background full collections - xlinka
    private static long SweepBytes => Engine.UseConstrainedResources ? 128L << 20 : 512L << 20;

    private static int _fullSeen = -1;
    private static long _fullAllocatedAt;
    private static int _sweepDue;

    // android builds run on a runtime with no background collection, asking for one there stops the game
    private static readonly bool NoBackgroundCollection = Type.GetType("Mono.RuntimeStructs") != null;

    // OUT OF A LOAD THE LARGE ARRAYS STILL PILE UP. -xlinka
    // a world that keeps loading pictures and meshes as people come and go makes dead large arrays that only a full
    // collection frees, and the runtime let ~3 GB of them sit in the large heap till memory ran short and its own full
    // pass stopped the game for 650-720 ms. out of a load a background pass runs once this many large bytes have been
    // made since the last full one, so the heap never grows into that. measured: peak heap 1413 MB -> 1079 MB on the
    // same churn, each pass stops the frame 2-4 ms - xlinka
    private static long SteadyLargeSweepBytes => Engine.UseConstrainedResources ? 256L << 20 : 1024L << 20;

    private static void Sweep(bool loading)
    {
        if (NoBackgroundCollection)
            return;
        int full = GC.CollectionCount(2);
        long allocated = GC.GetTotalAllocatedBytes(false);
        if (full != _fullSeen)
        {
            _fullSeen = full;
            _fullAllocatedAt = allocated;
            return;
        }
        long made = allocated - _fullAllocatedAt;
        bool due = loading ? made >= SweepBytes : made * (1.0 - _smallShare) >= SteadyLargeSweepBytes;
        if (!due || NearMemoryLimit())
            return;
        _fullAllocatedAt = allocated;
        Volatile.Write(ref _sweepDue, 1);
        RequestYoungCollection();
    }

    private static readonly AutoResetEvent _collectionDue = new(false);
    private static Thread? _collector;
    private static long _resumeYoungAt;
    private static int _requestedAtCollection;

    // only ever called from the frame, so the thread gets made once
    private static void RequestYoungCollection()
    {
        if (_collector == null)
        {
            _collector = new Thread(CollectWhenDue) { IsBackground = true, Name = "GC pacer", Priority = ThreadPriority.AboveNormal };
            _collector.Start();
        }
        Volatile.Write(ref _requestedAtCollection, GC.CollectionCount(0));
        _collectionDue.Set();
    }

    private static void CollectWhenDue()
    {
        while (true)
        {
            _collectionDue.WaitOne();
            if (Interlocked.Exchange(ref _sweepDue, 0) == 1)
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: false);
                continue;
            }
            if (Volatile.Read(ref _requestedAtCollection) != GC.CollectionCount(0)
                || Environment.TickCount64 < Volatile.Read(ref _resumeYoungAt) || NearMemoryLimit())
                continue;

            // a forced collection can page the world back in. skip requests queued during a slow one too
            var before = GC.GetTotalPauseDuration();
            GC.Collect(0, GCCollectionMode.Optimized, blocking: true, compacting: false);
            double pause = (GC.GetTotalPauseDuration() - before).TotalMilliseconds;
            if (pause >= 8)
                Volatile.Write(ref _resumeYoungAt, Environment.TickCount64 + (long)System.Math.Clamp(pause * 50, 500, 15000));
        }
    }
}
