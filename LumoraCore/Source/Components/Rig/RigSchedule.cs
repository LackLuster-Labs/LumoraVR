// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lumora.Core.Logging;

namespace Lumora.Core.Components.Rig;

// dependency-order rig constraints after body pose and before spring chains
// write local solved poses silently so remote-avatar solving cannot replicate them - xlinka
internal sealed class RigSchedule
{
    public const int Order = 1500;
    private const ulong RebuildEvery = 300;

    private static readonly ConditionalWeakTable<World, RigSchedule> Schedules = new();

    private sealed class Group
    {
        public Slot Root = null!;
        public readonly List<IRigStep> Members = new();
        public readonly List<IRigStep> Sequence = new();
        public bool Dirty = true;
        public ulong Asked = ulong.MaxValue;
        public ulong Ran = ulong.MaxValue;
        public ulong Built;
        public int Late;
        public int Loops;
        public int Shape;
        public readonly List<string> LoopNotes = new();
    }

    private readonly World _world;
    private readonly Dictionary<IRigStep, Group> _of = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Slot, Group> _groups = new();
    private readonly List<Group> _asked = new();
    private readonly RigLinks _links = new();
    private readonly HashSet<string> _complained = new();

    private RigSchedule(World world)
    {
        _world = world;
        world.AddFramePass(CatchUp);
    }

    public static RigSchedule For(World world) => Schedules.GetValue(world, w => new RigSchedule(w));

    public void Add(IRigStep step)
    {
        if (step.IsDestroyed || step.Slot == null || _of.ContainsKey(step))
            return;
        var group = GroupFor(RootOf(step.Slot));
        group.Members.Add(step);
        group.Dirty = true;
        _of[step] = group;
    }

    public void Remove(IRigStep step)
    {
        if (!_of.Remove(step, out var group))
            return;
        group.Members.Remove(step);
        group.Dirty = true;
        if (group.Members.Count == 0)
            _groups.Remove(group.Root);
    }

    public void Touch(IRigStep step)
    {
        if (_of.TryGetValue(step, out var group))
            group.Dirty = true;
    }

    // the group runs once a frame at the first member on the rig order, or the first member at all when none is, so an
    // object saved before the rig order existed keeps running where it did - xlinka
    public void Pulse(IRigStep step, int order)
    {
        if (!_of.TryGetValue(step, out var group))
        {
            Add(step);
            if (!_of.TryGetValue(step, out group))
                return;
        }
        ulong frame = _world.Time?.UpdateIndex ?? 0;
        if (group.Ran == frame)
            return;
        if (group.Asked != frame)
        {
            group.Asked = frame;
            _asked.Add(group);
        }
        if (group.Late > 0 && order < Order)
            return;
        Run(group, frame);
    }

    // a group whose late members were all off this frame still runs, a frame pass after the components
    private void CatchUp()
    {
        if (_asked.Count == 0)
            return;
        ulong frame = _world.Time?.UpdateIndex ?? 0;
        for (int i = 0; i < _asked.Count; i++)
        {
            var group = _asked[i];
            if (group.Asked == frame && group.Ran != frame && group.Members.Count > 0)
                Run(group, frame);
        }
        _asked.Clear();
    }

    private Group GroupFor(Slot root)
    {
        if (!_groups.TryGetValue(root, out var group))
        {
            group = new Group { Root = root };
            _groups[root] = group;
        }
        return group;
    }

    private Slot RootOf(Slot slot)
    {
        var top = _world.RootSlot;
        var at = slot;
        while (at.Parent != null && !ReferenceEquals(at.Parent, top))
            at = at.Parent;
        return at;
    }

    private void Run(Group group, ulong frame)
    {
        group.Ran = frame;
        int shape = Shape(group);
        if (group.Dirty || shape != group.Shape || frame - group.Built > RebuildEvery)
            Build(group, frame);
        group.Shape = Shape(group);
        var sequence = group.Sequence;
        float delta = _world.Time?.Delta ?? 1f / 60f;
        for (int i = 0; i < sequence.Count; i++)
        {
            var step = sequence[i];
            if (step.IsDestroyed || !step.RigLive)
                continue;
            try
            {
                step.RigRest();
            }
            catch (Exception ex)
            {
                Complain(step, ex);
            }
        }
        for (int i = 0; i < sequence.Count; i++)
        {
            var step = sequence[i];
            if (step.IsDestroyed || !step.RigLive)
                continue;
            try
            {
                step.RigStep(delta);
            }
            catch (Exception ex)
            {
                Complain(step, ex);
            }
        }
    }

    // which pieces run and what they read this frame, only what runs is ordered against each other
    private static int Shape(Group group)
    {
        unchecked
        {
            int hash = (int)2166136261;
            var members = group.Members;
            for (int i = 0; i < members.Count; i++)
            {
                var step = members[i];
                bool live = !step.IsDestroyed && step.RigLive;
                hash = (hash ^ (live ? 1 : 2)) * 16777619;
                if (live)
                    hash = (hash ^ step.RigShape) * 16777619;
            }
            return hash;
        }
    }

    private void Complain(IRigStep step, Exception ex)
    {
        string key = step.GetType().Name + ex.Message;
        if (_complained.Count < 256 && _complained.Add(key))
            Logger.Warn($"RigSchedule: {step.GetType().Name} on '{step.Slot?.SlotName.Value}' failed: {ex.Message}");
    }

    private void Build(Group group, ulong frame)
    {
        group.Dirty = false;
        group.Built = frame;
        var members = group.Members;
        for (int i = members.Count - 1; i >= 0; i--)
        {
            var step = members[i];
            if (step.IsDestroyed || step.Slot == null)
            {
                members.RemoveAt(i);
                _of.Remove(step);
                continue;
            }
            var root = RootOf(step.Slot);
            if (!ReferenceEquals(root, group.Root))
            {
                members.RemoveAt(i);
                var moved = GroupFor(root);
                moved.Members.Add(step);
                moved.Dirty = true;
                _of[step] = moved;
            }
        }

        int n = members.Count;
        group.Late = 0;
        var keys = new long[n];
        var place = TreeOrder(group.Root, members);
        for (int i = 0; i < n; i++)
        {
            var step = members[i];
            if (step is Component component)
            {
                if (component.UpdateOrder >= Order)
                    group.Late++;
                long slotAt = place.TryGetValue(step.Slot, out var p) ? p : int.MaxValue;
                keys[i] = slotAt * 64 + System.Math.Min(63, IndexOn(component));
            }
            else
            {
                keys[i] = long.MaxValue - n + i;
            }
        }

        // listed solvers go in list order and take the lists liveness
        var listed = new HashSet<IRigStep>(ReferenceEqualityComparer.Instance);
        foreach (var step in members)
            if (step is ChainSolver solver)
                solver.Holders.Clear();
        // a limit on a solvers bone is the solvers to apply, it stops applying itself
        foreach (var step in members)
            if (step is JointLimit limit)
                limit.Claimed = false;
        foreach (var step in members)
            if (step is ChainSolver solver)
                for (int b = 0; b < solver.Bones.Count; b++)
                    if (solver.Bones[b]?.Bone.Target is { } bone && ChainSolver.LimitOf(bone) is { } held)
                        held.Claimed = true;
        var edges = new List<HashSet<int>>(n);
        for (int i = 0; i < n; i++)
            edges.Add(new HashSet<int>());
        var index = new Dictionary<IRigStep, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < n; i++)
            index[members[i]] = i;
        foreach (var step in members)
        {
            if (step is not SolveOrder order)
                continue;
            int previous = -1;
            for (int s = 0; s < order.Solvers.Count; s++)
            {
                if (order.Solvers[s].Target is not ChainSolver solver || !index.TryGetValue(solver, out int at))
                    continue;
                listed.Add(solver);
                if (!solver.Holders.Contains(order))
                    solver.Holders.Add(order);
                if (previous >= 0 && previous != at)
                    edges[previous].Add(at);
                previous = at;
            }
        }

        // who writes which slot and on which channel
        var writers = new Dictionary<Slot, List<(int Member, bool Position, bool Rotation)>>();
        var reads = new List<(Slot Slot, bool Position, bool Rotation, bool World)>[n];
        var writes = new List<(Slot Slot, bool Position, bool Rotation, bool World)>[n];
        var own = new HashSet<Slot>[n];
        var seen = new HashSet<Slot>[n];
        for (int i = 0; i < n; i++)
        {
            _links.Clear();
            try
            {
                if (!members[i].IsDestroyed && members[i].RigLive)
                    members[i].RigLinks(_links);
            }
            catch (Exception ex)
            {
                Complain(members[i], ex);
            }
            reads[i] = new List<(Slot, bool, bool, bool)>(_links.Reads);
            writes[i] = new List<(Slot, bool, bool, bool)>(_links.Writes);
            own[i] = new HashSet<Slot>();
            seen[i] = new HashSet<Slot>();
            foreach (var read in _links.Reads)
                seen[i].Add(read.Slot);
            foreach (var (slot, position, rotation, _) in _links.Writes)
            {
                own[i].Add(slot);
                if (!writers.TryGetValue(slot, out var list))
                    writers[slot] = list = new List<(int, bool, bool)>(1);
                int at = list.FindIndex(e => e.Member == i);
                if (at >= 0)
                    list[at] = (i, list[at].Position || position, list[at].Rotation || rotation);
                else
                    list.Add((i, position, rotation));
            }
        }

        void Link(int from, int to)
        {
            if (from == to || listed.Contains(members[from]) && listed.Contains(members[to]))
                return;
            edges[from].Add(to);
        }

        for (int b = 0; b < n; b++)
        {
            foreach (var (slot, position, rotation, world) in reads[b])
            {
                if (!world)
                {
                    if (writers.TryGetValue(slot, out var direct))
                        foreach (var (a, wp, wr) in direct)
                            if (wp && position || wr && rotation)
                                Link(a, b);
                    continue;
                }
                for (var at = slot; at != null; at = at.Parent)
                {
                    bool self = ReferenceEquals(at, slot);
                    if (own[b].Contains(at))
                    {
                        if (!self)
                            break;
                        // reading a slot it poses itself, it still waits on another piece moving that slot as long
                        // as that one doesnt read it back, an aim placed by a position on the same slot - xlinka
                        if (writers.TryGetValue(at, out var mates))
                            foreach (var (a, wp, wr) in mates)
                                if (a != b && !seen[a].Contains(at) && (position && wp || rotation && wr))
                                    Link(a, b);
                        continue;
                    }
                    if (!writers.TryGetValue(at, out var list))
                        continue;
                    foreach (var (a, wp, wr) in list)
                    {
                        bool needs = self ? (position && wp) || (rotation && wr) : position ? wp || wr : rotation && wr;
                        if (needs)
                            Link(a, b);
                    }
                }
            }
            foreach (var (slot, position, rotation, world) in writes[b])
            {
                if (!world)
                    continue;
                for (var at = slot.Parent; at != null; at = at.Parent)
                {
                    if (own[b].Contains(at))
                        break;
                    if (!writers.TryGetValue(at, out var list))
                        continue;
                    foreach (var (a, wp, wr) in list)
                        if (position ? wp || wr : wr)
                            Link(a, b);
                }
            }
        }

        group.LoopNotes.Clear();
        Cycles(group, members, edges);

        var incoming = new int[n];
        for (int a = 0; a < n; a++)
            foreach (int b in edges[a])
                incoming[b]++;
        var ready = new PriorityQueue<int, long>();
        var done = new bool[n];
        for (int i = 0; i < n; i++)
            if (incoming[i] == 0)
                ready.Enqueue(i, keys[i]);
        group.Sequence.Clear();
        int loops = 0;
        while (group.Sequence.Count < n)
        {
            int next = -1;
            while (ready.Count > 0)
            {
                int candidate = ready.Dequeue();
                if (!done[candidate])
                {
                    next = candidate;
                    break;
                }
            }
            if (next < 0)
            {
                // a loop, the earliest piece in the tree goes first and the rest of the loop reads it
                long best = long.MaxValue;
                for (int i = 0; i < n; i++)
                    if (!done[i] && keys[i] < best)
                    {
                        best = keys[i];
                        next = i;
                    }
                loops++;
                if (group.LoopNotes.Count < 64)
                {
                    var waiting = new List<string>();
                    for (int a = 0; a < n; a++)
                        if (!done[a] && a != next && edges[a].Contains(next))
                            waiting.Add($"{members[a].GetType().Name} {members[a].Slot?.SlotName.Value}");
                    group.LoopNotes.Add($"{members[next].GetType().Name} {members[next].Slot?.SlotName.Value} <- {string.Join(", ", waiting)}");
                }
            }
            done[next] = true;
            group.Sequence.Add(members[next]);
            foreach (int b in edges[next])
                if (!done[b] && --incoming[b] == 0)
                    ready.Enqueue(b, keys[b]);
        }
        group.Loops = loops;
        Logger.Debug($"RigSchedule: '{group.Root.SlotName.Value}' {n} rig pieces ordered, {loops} loops cut");
    }

    // loops found for the debug notes, strongly connected parts of the graph
    private static void Cycles(Group group, List<IRigStep> members, List<HashSet<int>> edges)
    {
        int n = members.Count, counter = 0;
        var index = new int[n];
        var low = new int[n];
        var on = new bool[n];
        var stack = new Stack<int>();
        for (int i = 0; i < n; i++)
            index[i] = -1;
        void Visit(int v)
        {
            index[v] = low[v] = counter++;
            stack.Push(v);
            on[v] = true;
            foreach (int w in edges[v])
            {
                if (index[w] < 0)
                {
                    Visit(w);
                    low[v] = System.Math.Min(low[v], low[w]);
                }
                else if (on[w])
                    low[v] = System.Math.Min(low[v], index[w]);
            }
            if (low[v] != index[v])
                return;
            var part = new List<int>();
            int x;
            do
            {
                x = stack.Pop();
                on[x] = false;
                part.Add(x);
            } while (x != v);
            if (part.Count > 1 && group.LoopNotes.Count < 64)
                group.LoopNotes.Add("ring: " + string.Join(" -> ", part.Select(k => $"{members[k].GetType().Name} {members[k].Slot?.SlotName.Value}")));
        }
        for (int i = 0; i < n; i++)
            if (index[i] < 0)
                Visit(i);
    }

    private static int IndexOn(Component component)
    {
        var all = component.Slot.Components;
        for (int i = 0; i < all.Count; i++)
            if (ReferenceEquals(all[i], component))
                return i;
        return 0;
    }

    // ordered from each member's own path of child places, walking everything under root filed every slot of a whole
    // imported world on every rebuild, a frame spike and a pile of garbage each time - xlinka
    private static Dictionary<Slot, long> TreeOrder(Slot root, List<IRigStep> members)
    {
        var paths = new List<(Slot Slot, int[] Path)>();
        var seen = new HashSet<Slot>();
        var scratch = new List<int>();
        for (int i = 0; i < members.Count; i++)
        {
            var slot = members[i].Slot;
            if (slot == null || !seen.Add(slot))
                continue;
            if (PathOf(slot, root, scratch) is { } path)
                paths.Add((slot, path));
        }
        paths.Sort(static (a, b) => ComparePaths(a.Path, b.Path));
        var place = new Dictionary<Slot, long>(paths.Count);
        for (int i = 0; i < paths.Count; i++)
            place[paths[i].Slot] = i;
        return place;
    }

    // child places from root down, null when the slot is not under root through its children
    private static int[]? PathOf(Slot slot, Slot root, List<int> scratch)
    {
        scratch.Clear();
        for (var at = slot; !ReferenceEquals(at, root); at = at.Parent)
        {
            var parent = at.Parent;
            if (parent == null)
                return null;
            int place = parent.Children.IndexOf(at);
            if (place < 0)
                return null;
            scratch.Add(place);
        }
        var path = new int[scratch.Count];
        for (int i = 0; i < path.Length; i++)
            path[i] = scratch[scratch.Count - 1 - i];
        return path;
    }

    // a parent comes before everything under it, siblings in their order
    private static int ComparePaths(int[] a, int[] b)
    {
        int shared = System.Math.Min(a.Length, b.Length);
        for (int i = 0; i < shared; i++)
        {
            if (a[i] != b[i])
                return a[i].CompareTo(b[i]);
        }
        return a.Length.CompareTo(b.Length);
    }
}
