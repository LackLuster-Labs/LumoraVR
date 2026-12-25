// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Core;

public class HookManager : IDisposable
{
    public enum LockOwner
    {
        None,
        DataModel,  // main sync thread
        Implementer // platform main thread - xlinka
    }

    private readonly object _lockObj = new object();

    // take = owner then flag, release = flag then owner, a reader that sees the flag always sees the holder
    // the other order refuses a write just after the holder is done naming no holder, piss easy to get wrong -xlinka
    private volatile Thread? _lockingThread;
    private volatile LockOwner _lock;
    // re-entrant take count, only touched while holding
    private int _depth;

    // THE HOST'S SYNC THREAD GETS ITS TURN BETWEEN WORLD FRAMES
    // it polled for the model lock, and world frames with no gap between them, a host with no time left to draw, let go
    // only for a moment. in a 40 avatar world it got the lock 5-10 times a second, waiting 80% of the time, and a joiner
    // took three minutes where 35 s does. a waiting sync thread now says so, the world wakes it as it lets go and holds
    // its next take up to 2 ms for it. LUMORA_SYNC_TURN=0 polls as before -xlinka
    internal static readonly bool SyncTurn = Environment.GetEnvironmentVariable("LUMORA_SYNC_TURN") != "0";
    private static readonly long TurnHoldTicks = System.Diagnostics.Stopwatch.Frequency / 500;
    private readonly AutoResetEvent _letGo = new(false);
    private volatile bool _syncWaiting;

    internal WaitHandle LetGo => _letGo;

    internal bool SyncWaiting
    {
        set => _syncWaiting = value;
    }

    public World Owner { get; private set; }
    public LockOwner Lock => _lock;

    public bool CanCurrentThreadModify
    {
        get
        {
            if (Owner.State != World.WorldState.Running)
                return true;

            if (_lock == LockOwner.None)
                return true;

            // the holder can release between the two reads, free now is free
            return Thread.CurrentThread == _lockingThread || _lock == LockOwner.None;
        }
    }

    public bool HeldByCurrentThread => _lock != LockOwner.None && _lockingThread == Thread.CurrentThread;

    public HookManager(World owner)
    {
        Owner = owner;
    }

    // throws when modification isn't allowed
    public void ThreadCheck()
    {
        if (Owner.State != World.WorldState.Running)
            return;
        // decide from the same reads the message prints, in field write order
        var held = _lock;
        if (held == LockOwner.None)
            return;
        var holder = _lockingThread;
        if (holder == Thread.CurrentThread || _lock == LockOwner.None)
            return;

        throw new Exception($"Change from a thread without the lock refused. Lock is {held} on world " +
            $"'{Owner?.Name ?? "?"}', held by thread {holder?.ManagedThreadId.ToString() ?? "none"}, " +
            $"current thread {Environment.CurrentManagedThreadId}");
    }

    // blocks while another thread holds it
    public void DataModelLock(Thread ownerThread) => Take(ownerThread, LockOwner.DataModel);

    internal bool TryDataModelLock(Thread ownerThread)
    {
        if (!Monitor.TryEnter(_lockObj))
            return false;
        Entered(ownerThread, LockOwner.DataModel);
        return true;
    }

    public void DataModelUnlock() => Release(LockOwner.DataModel);

    // blocks while another thread holds it
    public void ImplementerLock(Thread ownerThread) => Take(ownerThread, LockOwner.Implementer);

    public void ImplementerUnlock() => Release(LockOwner.Implementer);

    // re-entrant, every take gets one exit and only the outermost release hands the world back
    // releasing on the owner flag alone leaves the world thread holding the monitor and sync waiting forever,
    // deadlock city -xlinka
    private void Take(Thread ownerThread, LockOwner kind)
    {
        if (_syncWaiting && kind == LockOwner.Implementer && !Monitor.IsEntered(_lockObj))
            HoldForSync();
        Monitor.Enter(_lockObj);
        Entered(ownerThread, kind);
    }

    private void Entered(Thread ownerThread, LockOwner kind)
    {
        if (_depth++ > 0)
            return;
        _lockingThread = ownerThread;
        _lock = kind;
    }

    // a release from a non-holder, or the wrong kind at the outermost take, is ignored so the sync loop's second
    // release after a clean one is harmless
    private void Release(LockOwner kind)
    {
        if (!Monitor.IsEntered(_lockObj) || (_depth == 1 && _lock != kind))
            return;
        if (--_depth == 0)
        {
            _lock = LockOwner.None;
            _lockingThread = null;
        }
        Monitor.Exit(_lockObj);
        if (_syncWaiting && !Monitor.IsEntered(_lockObj))
            _letGo.Set();
    }

    // the world's take waits a moment while the sync thread it just woke gets in
    private void HoldForSync()
    {
        long until = System.Diagnostics.Stopwatch.GetTimestamp() + TurnHoldTicks;
        var spin = new SpinWait();
        while (_syncWaiting && System.Diagnostics.Stopwatch.GetTimestamp() < until)
            spin.SpinOnce(-1);
    }

    public void Dispose()
    {
        Owner = null!;
        _lock = LockOwner.None;
        _lockingThread = null;
    }
}
