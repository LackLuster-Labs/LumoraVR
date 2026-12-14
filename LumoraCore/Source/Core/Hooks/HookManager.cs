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
    }

    public void Dispose()
    {
        Owner = null!;
        _lock = LockOwner.None;
        _lockingThread = null;
    }
}
