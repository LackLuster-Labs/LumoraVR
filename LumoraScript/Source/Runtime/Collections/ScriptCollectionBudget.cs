// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// warned past WarnAt, once per crossing, never stopped
// with the context, unreachable collections drop regardless of GC. without, a long-held list can stay counted -xlinka
public sealed class ScriptCollectionBudget
{
    public const long WarnBytes = 32L * 1024 * 1024;

    // item count past which a single list or dictionary is warned about
    public const int WarnItems = 65536;

    private const int FirstSweep = 4096;

    private readonly List<WeakReference<ScriptCollection>> _live = new();
    private readonly WeakReference<ScriptContextBase>? _owner;
    private int _sweepAt = FirstSweep;
    private int _reached;
    private long _used;
    private long _countAt;
    private bool _over;

    public ScriptCollectionBudget(long warnAt = WarnBytes)
    {
        WarnAt = warnAt;
        _countAt = warnAt;
    }

    // counts what the owners handles reach and warns the owner
    // owner held weakly, a list carried into a newer instance mustnt keep the old handle table alive
    public ScriptCollectionBudget(long warnAt, ScriptContextBase owner) : this(warnAt)
    {
        _owner = new WeakReference<ScriptContextBase>(owner);
    }

    public long WarnAt { get; }

    public long Used => _used;

    // as of the last count, for a budget with an owner
    public int LiveCollections => _owner != null ? _reached : _live.Count;

    internal void Track(ScriptCollection collection)
    {
        if (_owner != null)
            return;
        // swept each time the tracked count doubles, a script holding thousands of collections doesn't sweep on every new one
        if (_live.Count >= _sweepAt)
        {
            Recount();
            _sweepAt = Math.Max(FirstSweep, _live.Count * 2);
        }
        _live.Add(new WeakReference<ScriptCollection>(collection));
    }

    // past the mark recount, unreferenced data only leaves the total then
    // over WarnAt the next count waits for the total to double so a script far over isnt charged on every add
    internal void Take(long bytes)
    {
        if (_used + bytes > _countAt)
        {
            Recount();
            if (_used + bytes > WarnAt)
            {
                if (!_over)
                {
                    _over = true;
                    var room = WarnAt >= 1024 * 1024 ? $"{WarnAt / (1024 * 1024)} MiB" : $"{WarnAt / 1024} KiB";
                    Warn(ScriptWarning.Collections, $"lists, dictionaries and JSON hold more than {room} between them");
                }
                _countAt = 2 * (_used + bytes);
            }
            else
            {
                _over = false;
                _countAt = WarnAt;
            }
        }
        _used += bytes;
    }

    internal void Warn(ScriptWarning kind, string text)
    {
        if (_owner != null && _owner.TryGetTarget(out var owner))
            owner.Warn(kind, text);
    }

    internal void Give(long bytes) => _used = Math.Max(0, _used - bytes);

    private void Recount()
    {
        if (_owner == null)
            CountLive();
        else if (_owner.TryGetTarget(out var owner))
            CountReachable(owner);
    }

    private void CountLive()
    {
        long used = 0;
        _live.RemoveAll(entry =>
        {
            if (!entry.TryGetTarget(out var collection))
                return true;
            used += collection.Bytes;
            return false;
        });
        _used = used;
    }

    // a collection still being filled by the node that made it has no handle yet
    // a count taken part way through misses its contents so far, the next count picks them up
    private void CountReachable(ScriptContextBase owner)
    {
        var seen = new HashSet<ScriptCollection>();
        var pending = new Stack<ScriptCollection>();
        void Reach(ScriptCollection collection)
        {
            if (seen.Add(collection))
                pending.Push(collection);
        }

        int end = owner.HandleEnd;
        for (int handle = 1; handle < end; handle++)
        {
            if (owner.GetHandle(handle) is ScriptCollection held)
                Reach(held);
        }

        long used = 0;
        int reached = 0;
        Action<ScriptCollection> reach = Reach;
        while (pending.Count > 0)
        {
            var collection = pending.Pop();
            if (ReferenceEquals(collection.Budget, this))
            {
                used += collection.Bytes;
                reached++;
            }
            collection.ReachInside(reach);
        }
        _used = used;
        _reached = reached;
    }
}
