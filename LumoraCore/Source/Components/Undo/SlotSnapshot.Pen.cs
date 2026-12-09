// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// the undo pen. a big delete parks the object whole in the graveyard, writes its snapshot a slice a frame and then
// takes it down a slice a frame. an undo coming back loads into the pen a slice a frame and moves out whole once every
// part is in. the walks are the ones TakeOut and PutBack make, in the same order - xlinka
internal sealed partial class SlotSnapshot
{
    // under this many slots the frame still does the lot
    private const int PenFromSlots = 512;

    internal static bool WorthPenning(Slot slot)
    {
        int count = 0;
        var pending = new Stack<Slot>();
        pending.Push(slot);
        while (pending.Count > 0)
        {
            if (++count >= PenFromSlots)
                return true;
            foreach (var child in pending.Pop().Children)
                pending.Push(child);
        }
        return false;
    }

    internal bool WorthStaging(int counted, out int total)
    {
        total = counted;
        if (_saved is not DataTreeDictionary root)
            return false;
        var pending = new Stack<DataTreeDictionary>();
        pending.Push(root);
        while (pending.Count > 0 && total < PenFromSlots)
        {
            total++;
            if (pending.Pop().TryGetList("Children") is not { } children)
                continue;
            foreach (var child in children.Children)
            {
                if (child is DataTreeDictionary slot)
                    pending.Push(slot);
            }
        }
        return total >= PenFromSlots;
    }

    private static bool Spent(long until) => until > 0 && Stopwatch.GetTimestamp() >= until;

    // the snapshot of a parked object. every identity is reserved before anything is written, then each slot is
    // written with its pieces, parents before children, as one Save and CollectPieces would
    internal sealed class Taking
    {
        private readonly Slot _slot;
        private readonly SaveControl _control;
        private readonly string _name;
        private readonly Stack<Slot> _reserving = new();
        private readonly Stack<(Slot Slot, DataTreeList? Into)> _writing = new();
        private readonly List<Slot> _children = new();
        private SlotSnapshot? _snapshot;

        public Taking(Slot slot, ReferenceTranslator translator)
        {
            _slot = slot;
            _name = slot.Name.Value ?? string.Empty;
            _control = new SaveControl(slot, translator) { KeepAll = true };
            // the pen only takes an object nothing of which survives, so nothing is left out
            _control.LeaveOut(new HashSet<Slot>(), new HashSet<Component>());
            _reserving.Push(slot);
        }

        // null till whole
        public SlotSnapshot? Snapshot => _reserving.Count == 0 && _writing.Count == 0 ? _snapshot : null;

        // true once whole. one slot at least a call, until 0 runs to the end
        public bool Step(long until)
        {
            while (_reserving.Count > 0)
            {
                var slot = _reserving.Pop();
                if (!slot.IsDestroyed && _control.Writes(slot) && !_control.LeavesOut(slot))
                {
                    _control.ReserveWorkerIdentities(slot);
                    foreach (var component in slot.Components)
                    {
                        if (component != null && _control.Writes(component))
                            _control.ReserveWorkerIdentities(component);
                    }
                    var children = slot.Children;
                    for (int i = children.Count - 1; i >= 0; i--)
                        _reserving.Push(children[i]);
                }
                if (_reserving.Count == 0)
                    _writing.Push((_slot, null));
                if (Spent(until))
                    return false;
            }

            while (_writing.Count > 0)
            {
                var (slot, into) = _writing.Pop();
                if (slot.IsDestroyed)
                    continue;
                var node = slot.SaveOwn(_control);
                var children = new DataTreeList();
                node.Add("Children", children);
                if (into == null)
                {
                    node.Remove(slot.GetSyncMemberName(slot.IndexOfMember(slot.ParentSlotRef)));
                    _snapshot = new SlotSnapshot(slot.World!, _control.ReferenceTranslator, node, _name);
                }
                else
                {
                    into.Add(node);
                }

                var snapshot = _snapshot!;
                snapshot.AddPiece(slot);
                foreach (var component in slot.Components)
                {
                    if (component != null && _control.Writes(component) && !_control.LeavesOut(component))
                        snapshot.AddPiece(component);
                }
                _children.Clear();
                foreach (var child in slot.Children)
                {
                    if (child != null && _control.Writes(child) && !_control.LeavesOut(child))
                        _children.Add(child);
                }
                for (int i = _children.Count - 1; i >= 0; i--)
                    _writing.Push((_children[i], children));
                if (Spent(until) && _writing.Count > 0)
                    return false;
            }
            if (_snapshot is { _versions: null } done)
            {
                done._versions = new DataTreeDictionary();
                _control.StoreTypeVersions(done._versions);
            }
            return true;
        }
    }

    // takes a parked object down from the bottom, small subtrees whole, its root last. each piece goes the way the
    // whole object's destroy would take it
    internal sealed class Razing
    {
        private const int WholeUpTo = 64;

        private readonly Slot _root;
        private readonly List<Slot> _order = new();
        private int _next;

        public Razing(Slot root)
        {
            _root = root;
            Plan(root);
        }

        private int Plan(Slot slot)
        {
            int start = _order.Count;
            int size = 1;
            foreach (var child in slot.Children)
                size += Plan(child);
            if (size <= WholeUpTo)
                _order.RemoveRange(start, _order.Count - start);
            _order.Add(slot);
            return size;
        }

        // true once down. a refused piece ends it with one destroy of what is left, which lets out what it may not take
        public bool Step(long until)
        {
            while (_next < _order.Count)
            {
                var slot = _order[_next++];
                if (slot.IsDestroyed || (!ReferenceEquals(slot, _root) && !slot.IsDescendantOf(_root)))
                    continue;
                try
                {
                    slot.Destroy();
                }
                catch (UnauthorizedAccessException)
                {
                    _next = _order.Count;
                    if (!_root.IsDestroyed)
                        _root.Destroy();
                    return true;
                }
                if (Spent(until))
                    return _next >= _order.Count;
            }
            return true;
        }
    }

    // an undo loading into the pen. the caller holds startups and hook creation around each step
    internal sealed class Loading
    {
        private readonly SlotSnapshot _snapshot;
        private readonly LoadControl _control;
        private readonly bool _more;
        private readonly Queue<(Slot Slot, DataTreeNode Node)> _later = new();
        private Slot? _slot;

        public Loading(SlotSnapshot snapshot, bool more)
        {
            _snapshot = snapshot;
            _more = more;
            _control = new LoadControl(snapshot._world, snapshot._translator);
            if (snapshot._versions != null)
                _control.LoadTypeVersions(snapshot._versions);
        }

        public bool Done { get; private set; }

        public Slot? Slot => _slot;

        // true once every part is in, the load finished and paired. a throw ends it the way a failed load always has,
        // what loaded stays
        public bool Step(Slot pen, long until, Dictionary<RefID, RefID> rebuilt)
        {
            if (Done)
                return true;
            try
            {
                if (_slot == null)
                {
                    _slot = pen.AddSlot(string.Empty);
                    _slot.LoadShallow(_snapshot._saved!, _control, _later);
                }
                while (_later.Count > 0 && !_slot.IsDestroyed)
                {
                    var (slot, node) = _later.Dequeue();
                    if (!slot.IsDestroyed)
                        slot.LoadShallow(node, _control, _later);
                    if (Spent(until))
                        break;
                }
                if (_later.Count > 0 && !_slot.IsDestroyed)
                    return false;
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Undo: rebuilding '{_snapshot.Name}' failed: {ex.Message}");
            }
            Done = true;
            _control.FinishLoad(keepWaiting: _more);
            if (_slot is { IsDestroyed: false })
                _snapshot.Pair(rebuilt);
            return true;
        }
    }

    // out of the pen and in place, what the destroy let out hangs back on it
    internal void Landed(Dictionary<RefID, RefID> rebuilt)
    {
        HangBackSurvivors(rebuilt);
        _saved = null;
        _pieces.Clear();
        _survivors.Clear();
    }
}
