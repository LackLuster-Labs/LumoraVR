// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// regroup only connected affected nodes and inherit state from the previous group contributing the most nodes - xlinka
public sealed class ScriptNodeGroups
{
    private readonly World _world;
    private readonly HashSet<ScriptGraphNode> _nodes = new();
    private readonly List<ScriptNodeGroup> _groups = new();
    private readonly Dictionary<Slot, List<ScriptNodeGroup>> _byHome = new();
    private readonly HashSet<ScriptGraphNode> _touched = new();
    private readonly HashSet<ScriptNodeGroup> _touchedGroups = new();
    private readonly Dictionary<ScriptGraphNode, List<ScriptGraphNode>> _pointsAt = new();
    private readonly Dictionary<ScriptGraphNode, HashSet<ScriptGraphNode>> _pointedFrom = new();
    // refill the reused tick list between frames so regrouping during a tick takes effect next frame - xlinka
    private ScriptNodeGroup[] _ticking = Array.Empty<ScriptNodeGroup>();
    private int _tickingCount;
    private bool _tickingStale;
    private bool _dirty;
    private bool _whole;
    private bool _homesDirty;
    private bool _flushing;
    private Slot? _frame;

    internal ScriptNodeGroups(World world)
    {
        _world = world;
    }

    public World World => _world;

    public IReadOnlyList<ScriptNodeGroup> All
    {
        get
        {
            Flush();
            return _groups;
        }
    }

    public int NodeCount => _nodes.Count;

    // every node in the world grouped or not, for a lookup that would otherwise walk the whole tree for a few of them
    internal IReadOnlyCollection<ScriptGraphNode> Registered => _nodes;

    public int Regroups { get; private set; }

    // cards being taken down and grab bodies still to come, over frames
    internal ScriptCardWork Cards { get; } = new();

    public double LastRegroupMs { get; private set; }

    public int LastRegroupNodes { get; private set; }

    // slot every group's wires are drawn in, at the world origin so wire ends are world positions
    public Slot Frame
    {
        get
        {
            if (_frame is not { IsDestroyed: false })
                _frame = _world.RootSlot.AddLocalSlot("Node wires");
            return _frame;
        }
    }

    internal void Add(ScriptGraphNode node)
    {
        _nodes.Add(node);
        MarkDirty(node);
    }

    // nodes a graph is still being made into, out of every group till the maker lets them go, see ScriptGraphMaker
    private readonly HashSet<ScriptGraphNode> _held = new();

    internal void Hold(ScriptGraphNode node) => _held.Add(node);

    internal void Release(List<ScriptGraphNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (_held.Remove(node) && !node.IsDestroyed)
                MarkDirty(node);
        }
    }

    internal void Remove(ScriptGraphNode node)
    {
        _nodes.Remove(node);
        _held.Remove(node);
        // a closing world takes every node, so nothing is regrouped on the way: each one filed as touched and the
        // whole lot worked out again as the last went was a second of the close for a world of 286k nodes. its
        // groups dissolve when the last node goes, the same end a regroup with no members left comes to -xlinka
        if (_world.IsDisposed)
        {
            if (_nodes.Count == 0)
            {
                _touched.Clear();
                _touchedGroups.Clear();
                _pointsAt.Clear();
                _pointedFrom.Clear();
                Dispose();
            }
            return;
        }
        // read it now, a node going drops its group right after this
        if (node.CurrentGroup is { IsDestroyed: false } group)
            _touchedGroups.Add(group);
        MarkDirty(node);
        // no nodes left, flush now. a world shutting down ends its runs here
        if (_nodes.Count == 0)
            Flush();
    }

    internal void MarkDirty()
    {
        _dirty = true;
        _whole = true;
    }

    internal void MarkDirty(ScriptGraphNode node)
    {
        _touched.Add(node);
        _dirty = true;
    }

    internal void MarkHomes() => _homesDirty = true;

    // a whole object moved into or out of the undo pen, its nodes' own slots never moved so nothing marked them. a
    // group whose home just went into the pen is told first so its On Before Destroy flows get the last calls, as a
    // destroy would give them - xlinka
    internal void MovedUnder(Slot root)
    {
        var pending = new Stack<Slot>();
        var told = new HashSet<ScriptNodeGroup>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            if (slot.GetComponent<ScriptGraphNode>() is { IsDestroyed: false } node)
            {
                if (node.CurrentGroup is { IsDestroyed: false } group && told.Add(group))
                    group.KeepSwitch();
                MarkDirty(node);
            }
            foreach (var child in slot.Children)
                pending.Push(child);
        }
        MarkHomes();
    }

    public void Flush()
    {
        if (_flushing)
            return;
        if (_dirty)
        {
            _flushing = true;
            try
            {
                _dirty = false;
                bool whole = _whole;
                _whole = false;
                if (whole || !TryGrow())
                    Regroup(whole);
            }
            finally
            {
                _touched.Clear();
                _touchedGroups.Clear();
                _flushing = false;
            }
        }
        if (_homesDirty)
        {
            _homesDirty = false;
            UpdateHomes();
        }
    }

    internal void Tick(double now)
    {
        Cards.Tick();
        Flush();
        if (_tickingStale)
            RefillTicking();
        for (int i = 0; i < _tickingCount; i++)
        {
            var group = _ticking[i];
            if (group.IsDestroyed)
                continue;
            group.KeepSwitch();
            group.Tick(now);
        }
    }

    private void RefillTicking()
    {
        _tickingStale = false;
        int was = _tickingCount;
        if (_ticking.Length < _groups.Count)
            _ticking = new ScriptNodeGroup[System.Math.Max(16, _groups.Count * 2)];
        _groups.CopyTo(_ticking);
        _tickingCount = _groups.Count;
        if (was > _tickingCount)
            Array.Clear(_ticking, _tickingCount, was - _tickingCount);
    }

    // the groups whose home is this slot, the first On gives, without walking its children or making a list.
    // null when none -xlinka
    internal List<ScriptNodeGroup>? HomedOn(Slot slot)
    {
        Flush();
        return slot != null && !slot.IsDestroyed && _byHome.TryGetValue(slot, out var homed) ? homed : null;
    }

    // groups an event sent to a slot reaches, ones with nodes on it or whose home it is
    public List<ScriptNodeGroup> On(Slot slot)
    {
        Flush();
        var found = new List<ScriptNodeGroup>();
        if (slot == null || slot.IsDestroyed)
            return found;
        if (_byHome.TryGetValue(slot, out var homed))
            found.AddRange(homed);
        foreach (var child in slot.Children)
        {
            if (child.GetComponent<ScriptGraphNode>() is { Group: { } group } && !found.Contains(group))
                found.Add(group);
        }
        return found;
    }

    // a local press reaches every running group listening to that slot, one relayed from another users machine via
    // PressedWorn only reaches this wearers own groups
    internal void Pressed(Slot slot, User? presser, in float3 point)
    {
        Flush();
        foreach (var group in _groups)
            group.Runtime?.EnqueuePress(slot, presser, point);
    }

    internal void PressedWorn(Slot slot, User? presser, in float3 point)
    {
        Flush();
        foreach (var group in _groups)
            group.Runtime?.EnqueueWornPress(slot, presser, point);
    }

    // another user's touch on a control the local user made and wears, relayed here. only the wearer's own groups get it
    internal void WornTouch(Components.Touch.TouchControl control, Components.Touch.TouchResponse response, in Components.Touch.TouchContact contact)
    {
        Flush();
        foreach (var group in _groups)
            group.Runtime?.HearWornTouch(control, response, contact);
    }

    // another user's beam, typing, drop or tool press on a thing the local user made, relayed here the same way
    internal void HeardWorn(Slot source, ScriptSourceKind kind, User presser, in float3 point, string? text, Slot? other)
    {
        Flush();
        var local = source.World?.LocalUser;
        foreach (var group in _groups)
        {
            if (group.Runtime is { CanRun: true } runtime && ReferenceEquals(ScriptEventRules.WearerOf(group), local))
                runtime.Sources.HeardWorn(presser, source, kind, point, text, other);
        }
    }

    public static void AllBoards(World? world, List<NodeBoard> into)
    {
        into.Clear();
        if (world == null)
            return;
        if (world.ScriptsIfAny is { } scripts)
        {
            foreach (var group in scripts.Groups.All)
                into.Add(group);
        }
        var shaders = new List<ScriptGraphSpace>();
        ScriptGraphSpace.GetAll(world, shaders);
        foreach (var space in shaders)
        {
            if (space.Kind.Value == GraphKind.Shader)
                into.Add(space.Board);
        }
    }

    private bool Groups(ScriptGraphNode node)
        => _nodes.Contains(node) && !node.IsDestroyed && node.ShaderSpace == null && (_held.Count == 0 || !_held.Contains(node))
           && !UndoGraveyard.Holds(node.Slot);

    private static void Reached(ScriptGraphNode node, List<ScriptGraphNode> into)
    {
        into.Clear();
        foreach (var wire in node.Inputs)
        {
            if (wire.Node.Target is { } to)
                into.Add(to);
        }
        foreach (var wire in node.Exits)
        {
            if (wire.Node.Target is { } to)
                into.Add(to);
        }
        foreach (var value in node.Values)
        {
            if (value.Reference.Target is ScriptGraphNode to)
                into.Add(to);
        }
    }

    // what to work out again, every touched node, its group, whatever any of them points at and whatever points at
    // them, till nothing new turns up
    // a node coming back from the undo pen points at nothing itself but the one wired from it still points at it,
    // hence both directions
    private List<ScriptGraphNode> Affected(bool whole, HashSet<ScriptNodeGroup> from, HashSet<ScriptGraphNode> seen)
    {
        var members = new List<ScriptGraphNode>(whole ? _nodes.Count : 16);
        if (whole)
        {
            foreach (var group in _groups)
                from.Add(group);
            foreach (var node in _nodes)
            {
                seen.Add(node);
                if (Groups(node))
                    members.Add(node);
                else
                    node.AssignGroup(null);
            }
            return members;
        }

        // explicit stack, recursing a long node chain would go just as deep
        var pending = new Stack<ScriptGraphNode>();
        void Take(ScriptGraphNode node)
        {
            if (seen.Add(node))
                pending.Push(node);
        }
        foreach (var group in _touchedGroups)
        {
            if (!group.IsDestroyed && from.Add(group))
            {
                foreach (var member in group.Members)
                    Take(member);
            }
        }
        foreach (var node in _touched)
            Take(node);
        var reached = new List<ScriptGraphNode>();
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.CurrentGroup is { IsDestroyed: false } group && from.Add(group))
            {
                foreach (var member in group.Members)
                    Take(member);
            }
            if (Groups(node))
            {
                members.Add(node);
                Reached(node, reached);
                foreach (var to in reached)
                {
                    if (_nodes.Contains(to))
                        Take(to);
                }
            }
            else
                node.AssignGroup(null);
            if (_pointedFrom.TryGetValue(node, out var sources))
            {
                foreach (var source in sources)
                {
                    if (_nodes.Contains(source))
                        Take(source);
                }
            }
        }
        return members;
    }

    private void Index(bool whole, HashSet<ScriptGraphNode> seen)
    {
        if (whole)
        {
            _pointsAt.Clear();
            _pointedFrom.Clear();
        }
        var reached = new List<ScriptGraphNode>();
        foreach (var node in seen)
        {
            bool present = _nodes.Contains(node);
            if (present)
                Reached(node, reached);
            if (_pointsAt.TryGetValue(node, out var before))
            {
                // a regroup sees every member of the touched groups, nearly all of them wired the same as before. their
                // links stay filed, taking each one out and back in made a list and a set a node for nothing - xlinka
                if (present && SameTargets(before, reached))
                    continue;
                foreach (var to in before)
                {
                    if (_pointedFrom.TryGetValue(to, out var sources))
                    {
                        sources.Remove(node);
                        if (sources.Count == 0)
                            _pointedFrom.Remove(to);
                    }
                }
                _pointsAt.Remove(node);
            }
            if (!present)
            {
                _pointedFrom.Remove(node);
                continue;
            }
            if (reached.Count == 0)
                continue;
            var now = new List<ScriptGraphNode>(reached);
            _pointsAt[node] = now;
            foreach (var to in now)
            {
                if (!_pointedFrom.TryGetValue(to, out var sources))
                    _pointedFrom[to] = sources = new HashSet<ScriptGraphNode>();
                sources.Add(node);
            }
        }
    }

    private static bool SameTargets(List<ScriptGraphNode> filed, List<ScriptGraphNode> now)
    {
        if (filed.Count != now.Count)
            return false;
        for (int i = 0; i < filed.Count; i++)
        {
            if (!ReferenceEquals(filed[i], now[i]))
                return false;
        }
        return true;
    }

    private void Regroup(bool whole)
    {
        long started = Stopwatch.GetTimestamp();
        var previous = new HashSet<ScriptNodeGroup>();
        var seen = new HashSet<ScriptGraphNode>();
        var members = Affected(whole, previous, seen);
        Index(whole, seen);
        // sorted by id so every machine gets the same first node
        members.Sort(static (a, b) => a.ReferenceID.CompareTo(b.ReferenceID));

        var index = new Dictionary<ScriptGraphNode, int>(members.Count);
        var parent = new int[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            index[members[i]] = i;
            parent[i] = i;
        }
        int Find(int at)
        {
            while (parent[at] != at)
            {
                parent[at] = parent[parent[at]];
                at = parent[at];
            }
            return at;
        }
        void Join(int a, ScriptGraphNode? to)
        {
            if (to == null || !index.TryGetValue(to, out int b))
                return;
            int ra = Find(a), rb = Find(b);
            if (ra != rb)
                parent[System.Math.Max(ra, rb)] = System.Math.Min(ra, rb);
        }
        for (int i = 0; i < members.Count; i++)
        {
            var node = members[i];
            foreach (var wire in node.Inputs)
                Join(i, wire.Node.Target);
            foreach (var wire in node.Exits)
                Join(i, wire.Node.Target);
            foreach (var value in node.Values)
                Join(i, value.Reference.Target as ScriptGraphNode);
        }

        var parts = new Dictionary<int, List<ScriptGraphNode>>();
        for (int i = 0; i < members.Count; i++)
        {
            int root = Find(i);
            if (!parts.TryGetValue(root, out var part))
                parts[root] = part = new List<ScriptGraphNode>();
            part.Add(members[i]);
        }

        // biggest first, the largest part of a split keeps the old group
        var ordered = new List<List<ScriptGraphNode>>(parts.Values);
        ordered.Sort(static (a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : a[0].ReferenceID.CompareTo(b[0].ReferenceID));
        var claimed = new HashSet<ScriptNodeGroup>();
        var cameFrom = new Dictionary<ScriptGraphNode, ScriptNodeGroup?>(members.Count);
        foreach (var node in members)
            cameFrom[node] = node.CurrentGroup;
        var counts = new Dictionary<ScriptNodeGroup, int>();
        var made = new List<(ScriptNodeGroup Group, List<ScriptGraphNode> Nodes)>(ordered.Count);
        foreach (var part in ordered)
        {
            counts.Clear();
            ScriptNodeGroup? best = null;
            int most = 0;
            foreach (var node in part)
            {
                if (cameFrom[node] is not { IsDestroyed: false } from || claimed.Contains(from) || !previous.Contains(from))
                    continue;
                int count = counts.GetValueOrDefault(from) + 1;
                counts[from] = count;
                if (count > most || (count == most && best != null && from.Serial < best.Serial))
                {
                    most = count;
                    best = from;
                }
            }
            var group = best ?? new ScriptNodeGroup(this);
            claimed.Add(group);
            made.Add((group, part));
        }

        foreach (var (group, part) in made)
        {
            // the groups those nodes came from hand their stored values over when this one starts
            foreach (var node in part)
            {
                if (cameFrom[node] is { IsDestroyed: false } from && !ReferenceEquals(from, group))
                    group.TakesOverFrom(from);
            }
            group.SetMembers(part);
        }
        foreach (var old in previous)
        {
            if (!claimed.Contains(old))
                old.Dissolve();
        }
        _groups.RemoveAll(group => previous.Contains(group));
        foreach (var (group, _) in made)
            _groups.Add(group);
        _tickingStale = true;
        if (whole)
            UpdateHomes();
        else
        {
            foreach (var old in previous)
                Unhome(old);
            foreach (var (group, _) in made)
            {
                group.UpdateHome();
                Rehome(group);
            }
        }
        Regroups++;
        LastRegroupNodes = members.Count;
        LastRegroupMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
    }

    // fresh nodes can join a single existing group without rebuilding it. This avoids rebuilding an
    // ever-growing group for each spawned node. Removed nodes, rewires and bridges between groups
    // still need a full regroup - xlinka
    private bool TryGrow()
    {
        if (_touchedGroups.Count > 0 || _touched.Count == 0)
            return false;
        foreach (var node in _touched)
        {
            if (!Groups(node) || node.CurrentGroup != null)
                return false;
        }

        long started = Stopwatch.GetTimestamp();
        var fresh = new List<ScriptGraphNode>(_touched);
        fresh.Sort(static (a, b) => a.ReferenceID.CompareTo(b.ReferenceID));
        var index = new Dictionary<ScriptGraphNode, int>(fresh.Count);
        var parent = new int[fresh.Count];
        for (int i = 0; i < fresh.Count; i++)
        {
            index[fresh[i]] = i;
            parent[i] = i;
        }
        int Find(int at)
        {
            while (parent[at] != at)
            {
                parent[at] = parent[parent[at]];
                at = parent[at];
            }
            return at;
        }

        var anchors = new List<(int Node, ScriptNodeGroup Group)>();
        bool unsure = false;
        void Link(int from, ScriptGraphNode? to)
        {
            if (to == null)
                return;
            if (index.TryGetValue(to, out int other))
            {
                int ra = Find(from), rb = Find(other);
                if (ra != rb)
                    parent[System.Math.Max(ra, rb)] = System.Math.Min(ra, rb);
                return;
            }
            if (!Groups(to))
                return;
            if (to.CurrentGroup is { IsDestroyed: false } group)
                anchors.Add((from, group));
            else
                unsure = true;
        }
        var reached = new List<ScriptGraphNode>();
        for (int i = 0; i < fresh.Count && !unsure; i++)
        {
            Reached(fresh[i], reached);
            foreach (var to in reached)
                Link(i, to);
            if (_pointedFrom.TryGetValue(fresh[i], out var sources))
            {
                foreach (var source in sources)
                    Link(i, source);
            }
        }
        if (unsure)
            return false;

        var joins = new Dictionary<int, ScriptNodeGroup>();
        foreach (var (node, group) in anchors)
        {
            int root = Find(node);
            if (joins.TryGetValue(root, out var already))
            {
                if (!ReferenceEquals(already, group))
                    return false;
            }
            else
                joins[root] = group;
        }

        Index(false, new HashSet<ScriptGraphNode>(fresh));
        var parts = new Dictionary<int, List<ScriptGraphNode>>();
        for (int i = 0; i < fresh.Count; i++)
        {
            int root = Find(i);
            if (!parts.TryGetValue(root, out var part))
                parts[root] = part = new List<ScriptGraphNode>();
            part.Add(fresh[i]);
        }
        var own = new List<List<ScriptGraphNode>>();
        foreach (var (root, part) in parts)
        {
            if (joins.TryGetValue(root, out var group))
            {
                group.AddMembers(part);
                group.UpdateHomeAdding(part);
                if (!ReferenceEquals(group.IndexedHome, group.Slot))
                    Rehome(group);
            }
            else
                own.Add(part);
        }
        // same order a full regroup adds them in, biggest first
        own.Sort(static (a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : a[0].ReferenceID.CompareTo(b[0].ReferenceID));
        foreach (var part in own)
        {
            var made = new ScriptNodeGroup(this);
            made.SetMembers(part);
            _groups.Add(made);
            made.UpdateHome();
            Rehome(made);
        }
        _tickingStale = true;
        Regroups++;
        LastRegroupNodes = fresh.Count;
        LastRegroupMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        return true;
    }

    private void UpdateHomes()
    {
        foreach (var group in _groups)
            group.UpdateHome();
        IndexHomes();
    }

    private void IndexHomes()
    {
        _byHome.Clear();
        foreach (var group in _groups)
        {
            group.IndexedHome = null;
            Rehome(group);
        }
    }

    private void Unhome(ScriptNodeGroup group)
    {
        var at = group.IndexedHome;
        if (at == null)
            return;
        group.IndexedHome = null;
        if (_byHome.TryGetValue(at, out var list))
        {
            list.Remove(group);
            if (list.Count == 0)
                _byHome.Remove(at);
        }
    }

    private void Rehome(ScriptNodeGroup group)
    {
        Unhome(group);
        if (group.IsDestroyed || group.Slot is not { } home)
            return;
        if (!_byHome.TryGetValue(home, out var list))
            _byHome[home] = list = new List<ScriptNodeGroup>(1);
        list.Add(group);
        group.IndexedHome = home;
    }

    internal void Dispose()
    {
        foreach (var group in _groups)
            group.Dissolve();
        _groups.Clear();
        _byHome.Clear();
        _ticking = Array.Empty<ScriptNodeGroup>();
        _tickingCount = 0;
        _tickingStale = false;
    }
}
