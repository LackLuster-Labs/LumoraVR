// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using Lumora.Core.Logging;

namespace Lumora.Core;

// only one thread may hold the platform main thread role, its handed back on parking, real main thread calls
// and frame end. while its lent out main only handles synchronous window sends
// Yield parks after the deadline so main can draw the last state - xlinka
public sealed class WorldStepper : IDisposable
{
    public enum Outcome
    {
        Finished,
        Parked
    }

    private const int Idle = 0;
    private const int Running = 1;
    private const int Resting = 2;
    private const int Done = 3;

    // a parked main still wakes this often so the stuck watch keeps looking
    private const int WaitSliceMs = 250;
    // a take that fails is a bug in the hand over, the thread still holding it gets this long to let go
    private const int TakeGraceMs = 100;
    // main gets this long to pick up a call from the world frame, past it the frame takes the call back - xlinka
    private const int CallPickupMs = 10000;
    private const int CallLookMs = 2000;
    private const int CallQueued = 0;
    private const int CallTaken = 1;
    private const int CallDropped = 2;

    private static readonly double[] StuckLookSeconds = { 2.0, 5.0, 15.0, 30.0 };

    private static volatile WorldStepper? s_current;
    [ThreadStatic] private static int t_holdDepth;
    // world thread only, how long it has spent parked in total
    private static long s_parkedTicks;
    private static int s_heldCallNoted;

    private sealed class MainCall
    {
        public readonly Action Work;
        public readonly ManualResetEventSlim Done = new(false);
        public Exception? Error;
        public int Stage;

        public MainCall(Action work) => Work = work;
    }

    private readonly Thread _thread;
    private readonly IMainThreadRole _role;
    private readonly SemaphoreSlim _go = new(0);
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<MainCall> _calls = new();
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly int _mainThreadId;
    private readonly uint _mainNativeId;
    private volatile int _worldThreadId;
    private uint _worldNativeId;
    private volatile int _state;
    // stopwatch ticks the running frame parks at, 0 = never
    private long _parkAt;
    private volatile bool _noParking;
    private volatile bool _stopping;
    private volatile bool _broken;
    // main thread only
    private bool _mainHasRole = true;
    private Action? _frame;
    private long _waitingSince;
    private int _stuckLooks;
    private bool _disposed;

    public static WorldStepper? Current => s_current;

    public bool IsParked => _state == Resting;

    public bool IsFrameOpen => _state == Running || _state == Resting;

    public int WorldThreadId => _worldThreadId;

    // a hand over went wrong once, the world stays on main from here
    public bool Broken => _broken;

    // null when the platform cant lend its main thread role, an engine without it keeps the world on main for good.
    // main lets go and takes it straight back first so nothing depends on a role that wont come back
    public static WorldStepper? TryCreate(IMainThreadRole? role, int stackBytes = 16 * 1024 * 1024)
    {
        if (role == null || s_current != null)
            return null;
        if (!role.Release())
            return null;
        if (!role.Take())
        {
            role.Take(force: true);
            Logger.Error("WorldStepper: the platform let go of its main thread role and would not hand it back, the world stays on main");
            return null;
        }
        return new WorldStepper(role, stackBytes);
    }

    private WorldStepper(IMainThreadRole role, int stackBytes)
    {
        _role = role;
        _mainThreadId = Environment.CurrentManagedThreadId;
        _mainNativeId = StuckThreadReport.CurrentThreadId();
        _thread = new Thread(Run, stackBytes) { IsBackground = true, Name = "Lumora world" };
        s_current = this;
        _thread.Start();
    }

    public static bool OnWorldThread
    {
        get
        {
            var stepper = s_current;
            return stepper != null && Environment.CurrentManagedThreadId == stepper._worldThreadId;
        }
    }

    // wall clock minus the time this thread spent parked, so a world frame times its work and not the waiting
    public static long Clock()
    {
        long now = Stopwatch.GetTimestamp();
        var stepper = s_current;
        return stepper != null && Environment.CurrentManagedThreadId == stepper._worldThreadId ? now - s_parkedTicks : now;
    }

    // a point the world frame can stop at. true when it did stop, so a caller timing items can restart its clock
    public static bool Yield()
    {
        var stepper = s_current;
        if (stepper == null)
            return false;
        long at = Volatile.Read(ref stepper._parkAt);
        if (at == 0 || Stopwatch.GetTimestamp() < at)
            return false;
        return stepper.ParkHere();
    }

    // around anything holding a lock main could want, a frame parked inside it would wait on main while main waits on it
    public static ParkHold HoldPark()
    {
        t_holdDepth++;
        return new ParkHold(true);
    }

    public readonly struct ParkHold : IDisposable
    {
        private readonly bool _held;

        internal ParkHold(bool held) => _held = held;

        public void Dispose()
        {
            if (_held && t_holdDepth > 0)
                t_holdDepth--;
        }
    }

    // world thread work that needs the real main thread, the one that owns the window. the role goes with it and the world
    // thread waits. anywhere else it just runs here as it always did
    public static void RunOnMain(Action work)
    {
        var stepper = s_current;
        if (stepper == null || Environment.CurrentManagedThreadId != stepper._worldThreadId || stepper._stopping)
        {
            work();
            return;
        }
        stepper.CallMain(work);
    }

    public static T RunOnMain<T>(Func<T> work)
    {
        var stepper = s_current;
        if (stepper == null || Environment.CurrentManagedThreadId != stepper._worldThreadId || stepper._stopping)
            return work();
        T result = default!;
        stepper.CallMain(() => result = work());
        return result;
    }

    // fire and forget onto main between world frames, never while one is open. no stepper or already on main = now
    public static void PostToMain(Action work)
    {
        var stepper = s_current;
        if (stepper == null || (Environment.CurrentManagedThreadId == stepper._mainThreadId && !stepper.IsFrameOpen))
        {
            work();
            return;
        }
        stepper._posted.Enqueue(work);
    }

    internal void Post(Action work) => _posted.Enqueue(work);

    // main thread, between world frames
    public void DrainPosted()
    {
        for (int count = _posted.Count; count > 0 && _posted.TryDequeue(out var work); count--)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Logger.Error($"WorldStepper: posted work failed: {ex}");
            }
        }
    }

    // main thread. starts a frame on the world thread and lends it the role, Pump has to follow. the frame parks itself
    // at the first safe point past parkAtTicks, 0 = never
    public void Begin(Action frame, long parkAtTicks)
    {
        if (_state != Idle)
            throw new InvalidOperationException($"World frame already open ({_state}).");
        _frame = frame;
        HandOver(parkAtTicks);
    }

    // main thread, continues a parked frame, Pump has to follow
    public void Resume(long parkAtTicks)
    {
        if (_state != Resting)
            return;
        HandOver(parkAtTicks);
    }

    private void HandOver(long parkAtTicks)
    {
        Volatile.Write(ref _parkAt, _noParking ? 0 : parkAtTicks);
        _state = Running;
        if (_mainHasRole)
        {
            _mainHasRole = false;
            if (!_role.Release())
                Broke("main could not let go of the main thread role");
        }
        _go.Release();
    }

    // main thread. sleeps till the open frame finishes or parks, running what it hands back meanwhile, and holds the
    // role again when it returns
    public Outcome Pump()
    {
        _waitingSince = Stopwatch.GetTimestamp();
        _stuckLooks = 0;
        while (true)
        {
            int state = _state;
            if (state == Resting)
            {
                MainTakes();
                return Outcome.Parked;
            }
            if (state == Done)
            {
                MainTakes();
                Volatile.Write(ref _parkAt, 0);
                _state = Idle;
                return Outcome.Finished;
            }
            if (state == Idle)
            {
                MainTakes();
                return Outcome.Finished;
            }
            if (ServeCalls())
                continue;
            WatchStuck(Stopwatch.GetTimestamp());
            _role.Wait(_wake, WaitSliceMs);
        }
    }

    // main thread, for shutdown. runs a parked frame to its end with parking off, false if it did not finish in time.
    // main holds the role when it returns either way, after a hang it takes it by force
    public bool Finish(int timeoutMs)
    {
        _noParking = true;
        Volatile.Write(ref _parkAt, 0);
        long until = Stopwatch.GetTimestamp() + (long)(timeoutMs * (Stopwatch.Frequency / 1000.0));
        while (true)
        {
            int state = _state;
            if (state == Idle)
                break;
            if (state == Done)
            {
                MainTakes();
                _state = Idle;
                break;
            }
            // parked before, or just before it saw parking go off
            if (state == Resting)
            {
                HandOver(0);
                continue;
            }
            if (ServeCalls())
                continue;
            if (Stopwatch.GetTimestamp() >= until)
            {
                Logger.Error($"WorldStepper: the world frame did not finish within {timeoutMs} ms of shutdown, main takes the platform back by force");
                _broken = true;
                if (!_mainHasRole)
                {
                    _role.Take(force: true);
                    _mainHasRole = true;
                }
                return false;
            }
            _role.Wait(_wake, WaitSliceMs);
        }
        MainTakes();
        DrainPosted();
        return true;
    }

    // main thread
    private void MainTakes()
    {
        if (_mainHasRole)
            return;
        if (!TakeRole())
            Broke("main could not take the main thread role back");
        _mainHasRole = true;
    }

    // world thread
    private void WorldTakes()
    {
        if (!TakeRole())
            Broke("the world thread could not take the main thread role");
    }

    // world thread
    private void WorldGives()
    {
        if (!_role.Release())
            Broke("the world thread could not let go of the main thread role");
    }

    private bool TakeRole()
    {
        if (_role.Take())
            return true;
        long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * TakeGraceMs / 1000;
        var spin = new SpinWait();
        while (Stopwatch.GetTimestamp() < until)
        {
            spin.SpinOnce(-1);
            if (_role.Take())
                return true;
        }
        _role.Take(force: true);
        return false;
    }

    private void Broke(string what)
    {
        if (!_broken)
            Logger.Error($"WorldStepper: {what}, the world stays on main from the next frame");
        _broken = true;
    }

    private bool ParkHere()
    {
        if (Environment.CurrentManagedThreadId != _worldThreadId || t_holdDepth > 0 || _noParking || _state != Running)
            return false;
        long parkedAt = Stopwatch.GetTimestamp();
        Volatile.Write(ref _parkAt, 0);
        WorldGives();
        _state = Resting;
        _wake.Set();
        _go.Wait();
        WorldTakes();
        s_parkedTicks += Stopwatch.GetTimestamp() - parkedAt;
        return true;
    }

    // world thread. the role goes to main for the call and comes back after, the world thread waits in between
    private void CallMain(Action work)
    {
        // held means a lock main may want, the 12-02 save hang was exactly this with main reading the world it waited on - xlinka
        if (t_holdDepth > 0 && Interlocked.Exchange(ref s_heldCallNoted, 1) == 0)
            Logger.Log($"WorldStepper: a world frame waits on main while holding a lock main may want, the call must not touch world locks\n{Environment.StackTrace}");
        var call = new MainCall(work);
        WorldGives();
        _calls.Enqueue(call);
        _wake.Set();
        if (!call.Done.Wait(CallPickupMs))
        {
            if (Interlocked.CompareExchange(ref call.Stage, CallDropped, CallQueued) == CallQueued)
            {
                WorldTakes();
                throw new TimeoutException($"main did not pick up a call from the world frame within {CallPickupMs} ms");
            }
            // main is running it and has the role, leaving now would put two threads on the platform, so it reports instead - xlinka
            uint main = _mainNativeId;
            for (int looks = 1; !call.Done.Wait(CallLookMs); looks++)
            {
                if (looks is not (1 or 3 or 8) && looks % 30 != 0)
                    continue;
                double seconds = (CallPickupMs + looks * (double)CallLookMs) / 1000.0;
                Logger.Warn($"WorldStepper: a call the world frame handed to main has waited {seconds:0} s, the stuck report below is main");
                ThreadPool.UnsafeQueueUserWorkItem(_ => StuckThreadReport.Write(main, seconds), null);
            }
        }
        call.Done.Dispose();
        WorldTakes();
        if (call.Error != null)
            ExceptionDispatchInfo.Capture(call.Error).Throw();
    }

    // main thread inside Pump or Finish, the role is free while a call waits
    private bool ServeCalls()
    {
        bool any = false;
        while (_calls.TryDequeue(out var call))
        {
            if (Interlocked.CompareExchange(ref call.Stage, CallTaken, CallQueued) != CallQueued)
                continue;
            any = true;
            MainTakes();
            try
            {
                call.Work();
            }
            catch (Exception ex)
            {
                call.Error = ex;
            }
            finally
            {
                _mainHasRole = false;
                if (!_role.Release())
                    Broke("main could not hand the main thread role back after a call");
                call.Done.Set();
            }
        }
        if (any)
        {
            _waitingSince = Stopwatch.GetTimestamp();
            _stuckLooks = 0;
        }
        return any;
    }

    // the main thread watch only ever sees main sat in Pump, the stuck thing is the world thread
    private void WatchStuck(long now)
    {
        if (_stuckLooks >= StuckLookSeconds.Length)
            return;
        double seconds = (now - _waitingSince) / (double)Stopwatch.Frequency;
        if (seconds < StuckLookSeconds[_stuckLooks])
            return;
        _stuckLooks++;
        uint world = _worldNativeId;
        Logger.Warn($"WorldStepper: the world frame has run {seconds:0} s without stopping, the stuck report below is the world thread");
        ThreadPool.UnsafeQueueUserWorkItem(_ => StuckThreadReport.Write(world, seconds), null);
    }

    private void Run()
    {
        _worldThreadId = Environment.CurrentManagedThreadId;
        _worldNativeId = StuckThreadReport.CurrentThreadId();
        SynchronizationContext.SetSynchronizationContext(new WorldStepContext(this));

        while (true)
        {
            _go.Wait();
            if (_stopping)
                break;
            var frame = _frame;
            _frame = null;
            WorldTakes();
            try
            {
                frame?.Invoke();
            }
            catch (Exception ex)
            {
                Logger.Error($"WorldStepper: world frame threw: {ex}");
            }
            finally
            {
                WorldGives();
                _state = Done;
                _wake.Set();
            }
        }
    }

    // after Finish. a frame still open stays where it is, waking it now would run it beside main
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stopping = true;
        _noParking = true;
        if (_state == Idle || _state == Done)
        {
            _go.Release();
            if (!_thread.Join(2000))
                Logger.Warn("WorldStepper: the world thread did not stop, leaving it to the process exit");
        }
        else
        {
            Logger.Warn($"WorldStepper: a world frame was still open at shutdown ({(_state == Resting ? "parked" : "running")}), leaving its thread to the process exit");
        }
        if (ReferenceEquals(s_current, this))
            s_current = null;
        if (!_thread.IsAlive)
            _wake.Dispose();
    }
}
