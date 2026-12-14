// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace Lumora.Godot.Helpers;

// Render layers are shared by all views in a frame. Allocate one bit per camera inclusion/exclusion group: fourteen bits (5–10, 24–31). - xlinka
// Inactive cameras release groups when needed; still captures claim theirs before drawing. Only fourteen groups can capture concurrently. - xlinka
// Traverse lists on changes, catch new renderers on tree entry and recheck overwritten layers incrementally. - xlinka
internal static class CameraHiding
{
    // a leave-out group needs every other view to draw its bit and some fixed masks stop at twenty bits, so those
    // groups take the low bits first and film-alone groups, which only the listing cameras draw, the high ones
    private const uint LowBits = 0x7E0;
    private const uint HighBits = 0xFF000000;
    public const uint PoolBits = LowBits | HighBits;
    public const int Capacity = 14;

    // left out objects drop every view band. SHADOW_BANDS only carry the shadow stand-ins of moving objects and every
    // view keeps those
    private const uint ViewBands = ~(PoolBits | (uint)RenderHelper.SHADOW_BANDS);

    // eye camera mask (LumoraEngineRunner), only ever loses EyesSkip bits
    private const uint EyesMask = RenderHelper.EYES_MASK;

    public const int MaxCameras = 64;

    private const int ChecksPerFrame = 256;

    private sealed class Lister
    {
        public Node3D[] Solo = Array.Empty<Node3D>();
        public Node3D[] Out = Array.Empty<Node3D>();
        public uint Mask;
        // films only its selective list, even before any of it has a node
        public bool Alone;
    }

    private readonly record struct Group(ulong Solo, ulong Out, uint Bands);

    private struct Marks
    {
        public ulong Solo;
        public ulong Cut;
        public ulong Out;
    }

    private sealed class Worn
    {
        public uint Original;
        public uint Written;
        public Group Group;
        public int Stamp;
        public Callable Exit;
    }

    private sealed class Held
    {
        public uint Bit;
        public int Count;
    }

    private static readonly object Gate = new();
    private static readonly Lister?[] Listers = new Lister?[MaxCameras];
    private static readonly Dictionary<Node3D, Marks> Roots = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Group, Held> Bits = new();
    private static readonly Group[] ByBit = new Group[32];
    private static readonly Dictionary<VisualInstance3D, Worn> WornBy = new(ReferenceEqualityComparer.Instance);
    private static readonly List<VisualInstance3D> Arrived = new();
    private static readonly List<VisualInstance3D> Rounds = new();
    private static int _round;

    // rebuild scratch, also caches what is above each node walked this frame
    private static readonly Dictionary<VisualInstance3D, Marks> Found = new(ReferenceEqualityComparer.Instance);
    private static readonly List<VisualInstance3D> Gone = new();
    private static readonly List<(VisualInstance3D Node, Group Group, uint Original, uint Plain)> Planned = new();
    private static readonly Dictionary<Group, uint> HadBits = new();
    private static readonly Dictionary<Node, (bool Any, Marks Marks)> Above = new(ReferenceEqualityComparer.Instance);
    private static readonly List<Node> Path = new();

    private static uint _used;
    private static int _stamp;
    private static uint _eyesSkip;
    private static int _version;
    private static bool _warned;
    private static SceneTree? _watched;
    private static bool _watchingAdded;

    // places whose camera isnt filming, and which of those sit out of the table because the bits ran out
    private static ulong _idle;
    private static ulong _benched;
    private static bool _crowded;
    private static readonly HashSet<Group> Distinct = new();

    // bumps when a group gains or loses its bit, views caching their mask recompute
    public static int Version => Volatile.Read(ref _version);

    // group bits the eyes never draw, filmed alone or left out of a band the eyes skip anyway
    public static uint EyesSkip => Volatile.Read(ref _eyesSkip);

    public static int Hidden
    {
        get { lock (Gate) return WornBy.Count; }
    }

    public static int GroupsInUse
    {
        get { lock (Gate) return Bits.Count; }
    }

    // a fixed mask that draws the low pool draws the high one too, so leave-out groups on high bits still show for it
    public static uint Widen(uint mask) => (mask & LowBits) == LowBits ? mask | HighBits : mask;

    // said by the texture a camera films into, every frame and before a still. a camera never said to be idle
    // keeps its groups
    public static void SetFilming(int index, bool filming)
    {
        if (index < 0 || index >= MaxCameras)
            return;
        ulong me = 1UL << index;
        lock (Gate)
        {
            bool idle = !filming;
            if (((_idle & me) != 0) == idle)
                return;
            _idle = idle ? _idle | me : _idle & ~me;
            if (Listers[index] == null)
                return;
            // under the limit every camera keeps its bits whether it films or not, nothing to redo. over it a benched
            // camera starting to film wants its groups back and one going idle can hand its bits on
            if (_crowded && ((_benched & me) != 0) == !idle)
                Rebuild();
        }
    }

    // an object's layers with no hiding applied, null while it is in no group
    public static uint? OriginalOf(VisualInstance3D node)
    {
        lock (Gate)
            return WornBy.TryGetValue(node, out var worn) && node.Layers == worn.Written ? worn.Original : null;
    }

    // -1 when every place is taken
    public static int Join()
    {
        lock (Gate)
        {
            for (int i = 0; i < MaxCameras; i++)
            {
                if (Listers[i] != null)
                    continue;
                Listers[i] = new Lister();
                _idle &= ~(1UL << i);
                Watch(true);
                return i;
            }
        }
        return -1;
    }

    public static void Leave(int index)
    {
        if (index < 0 || index >= MaxCameras)
            return;
        lock (Gate)
        {
            if (Listers[index] == null)
                return;
            Listers[index] = null;
            _idle &= ~(1UL << index);
            Rebuild();
            bool any = false;
            foreach (var lister in Listers)
                any |= lister != null;
            if (!any)
                Watch(false);
        }
    }

    // applied right away when any of it changed
    public static void Set(int index, bool alone, List<Node3D> solo, List<Node3D> leftOut, uint mask)
    {
        if (index < 0 || index >= MaxCameras)
            return;
        lock (Gate)
        {
            var lister = Listers[index];
            if (lister == null)
                return;
            if (lister.Alone == alone && lister.Mask == mask && Same(lister.Solo, solo) && Same(lister.Out, leftOut))
                return;
            lister.Alone = alone;
            lister.Solo = solo.ToArray();
            lister.Out = leftOut.ToArray();
            lister.Mask = mask;
            Rebuild();
        }
    }

    // camera is the place from Join, -1 for a view with no lists like mirrors and probes. bits no group holds stay as
    // the view asked
    public static uint ViewMask(uint baseMask, int camera = -1)
    {
        lock (Gate)
        {
            if (_used == 0)
                return baseMask;
            ulong me = camera >= 0 && camera < MaxCameras ? 1UL << camera : 0UL;
            bool alone = me != 0 && Listers[camera]?.Alone == true;
            uint mask = baseMask & ~_used;
            for (uint left = _used; left != 0; left &= left - 1)
            {
                int bit = System.Numerics.BitOperations.TrailingZeroCount(left);
                uint b = 1u << bit;
                var group = ByBit[bit];
                bool draws = (group.Solo & me) != 0
                    || (!alone && group.Out != 0 && (group.Out & me) == 0 && (baseMask & group.Bands) != 0);
                if (draws)
                    mask |= b;
            }
            return mask;
        }
    }

    private static bool Same(Node3D[] had, List<Node3D> now)
    {
        if (had.Length != now.Count)
            return false;
        for (int i = 0; i < had.Length; i++)
        {
            if (!ReferenceEquals(had[i], now[i]))
                return false;
        }
        return true;
    }

    private static void Watch(bool on)
    {
        var tree = global::Godot.Engine.GetMainLoop() as SceneTree;
        if (on && _watched == null && tree != null)
        {
            _watched = tree;
            tree.ProcessFrame += OnFrame;
            WatchAdded(Roots.Count > 0);
        }
        else if (!on && _watched != null)
        {
            WatchAdded(false);
            if (GodotObject.IsInstanceValid(_watched))
                _watched.ProcessFrame -= OnFrame;
            _watched = null;
            Arrived.Clear();
            Rounds.Clear();
        }
    }

    // settled next frame, a renderer usually gets its layers just after it enters the tree
    private static void OnNodeAdded(Node node)
    {
        if (node is not VisualInstance3D visual)
            return;
        lock (Gate)
        {
            if (Roots.Count > 0)
                Arrived.Add(visual);
        }
    }

    // the tree hands every node it takes over as a managed object and one the engine made itself, every skeleton's
    // simulator, gets a wrapper built right there, so arrivals are only watched while a listed root can be above them
    private static void WatchAdded(bool on)
    {
        var tree = _watched;
        if (on == _watchingAdded || tree == null)
            return;
        _watchingAdded = on;
        if (!GodotObject.IsInstanceValid(tree))
            return;
        if (on)
            tree.NodeAdded += OnNodeAdded;
        else
            tree.NodeAdded -= OnNodeAdded;
    }

    // a hidden renderer says itself when it leaves the tree, the tree's own removal signal cost about a second of
    // wrappers on every machine each time someone left -xlinka
    private static void WatchExit(VisualInstance3D node, Worn worn)
    {
        worn.Exit = Callable.From(() => OnWornExit(node));
        node.Connect(Node.SignalName.TreeExiting, worn.Exit);
    }

    private static void UnwatchExit(VisualInstance3D node, Worn worn)
    {
        if (GodotObject.IsInstanceValid(node) && node.IsConnected(Node.SignalName.TreeExiting, worn.Exit))
            node.Disconnect(Node.SignalName.TreeExiting, worn.Exit);
    }

    private static void OnWornExit(VisualInstance3D node)
    {
        lock (Gate)
        {
            if (WornBy.ContainsKey(node) && Release(node))
                Publish();
        }
    }

    private static void OnFrame()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("CameraHiding");
        lock (Gate)
        {
            bool changed = false;
            if (Arrived.Count > 0)
            {
                Above.Clear();
                foreach (var node in Arrived)
                    changed |= Settle(node);
                Arrived.Clear();
                Above.Clear();
            }
            // recheck renderers that wrote over their group bit, a few hundred a frame round all the hidden ones
            if (WornBy.Count > 0)
            {
                if (_round >= Rounds.Count)
                {
                    Rounds.Clear();
                    Rounds.AddRange(WornBy.Keys);
                    _round = 0;
                }
                int end = Math.Min(Rounds.Count, _round + ChecksPerFrame);
                for (; _round < end; _round++)
                {
                    var node = Rounds[_round];
                    if (!WornBy.TryGetValue(node, out var worn))
                        continue;
                    if (!GodotObject.IsInstanceValid(node))
                        changed |= Release(node);
                    else if (node.Layers != worn.Written)
                        changed |= Settle(node);
                }
            }
            if (changed)
                Publish();
        }
    }

    // marks from every listed root above a node, itself included. renderers arriving together mostly share parents so
    // what is above each node passed is kept for the rest of the frame
    private static bool MarksAbove(Node node, out Marks marks)
    {
        marks = default;
        bool any = false;
        Path.Clear();
        for (Node? at = node; at != null; at = at.GetParent())
        {
            if (Above.TryGetValue(at, out var known))
            {
                any = known.Any;
                marks = known.Marks;
                break;
            }
            Path.Add(at);
        }
        for (int i = Path.Count - 1; i >= 0; i--)
        {
            if (Path[i] is Node3D spatial && Roots.TryGetValue(spatial, out var m))
            {
                marks.Solo |= m.Solo;
                marks.Cut |= m.Cut;
                marks.Out |= m.Out;
                any = true;
            }
            Above[Path[i]] = (any, marks);
        }
        return any;
    }

    private static bool Settle(VisualInstance3D node)
    {
        if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree())
            return WornBy.ContainsKey(node) && Release(node);
        if (!MarksAbove(node, out var above))
            return WornBy.ContainsKey(node) && Release(node);
        var marks = Unbenched(above);
        if ((marks.Solo & ~marks.Cut) == 0 && marks.Out == 0)
            return WornBy.ContainsKey(node) && Release(node);
        if (Hooks.EyeViewShadows.IsCopy(node) || Hooks.ViewPoseCopies.SkippedByCameras(node))
            marks.Solo = 0;
        return Wear(node, marks);
    }

    private static bool Plan(VisualInstance3D node, in Marks marks, out Group group, out uint original, out uint plain)
    {
        uint current = node.Layers;
        // a renderer that wrote its layers since then wins, those are the object's own
        original = WornBy.TryGetValue(node, out var worn) && current == worn.Written ? worn.Original : current;
        plain = original & ~PoolBits;

        ulong outs = 0;
        ulong listed = marks.Out;
        for (int i = 0; listed != 0 && i < MaxCameras; i++, listed >>= 1)
        {
            // left out only by cameras that would have filmed it
            if ((listed & 1) != 0 && Listers[i] is { } lister && (lister.Mask & plain & ViewBands) != 0)
                outs |= 1UL << i;
        }
        ulong solos = marks.Solo & ~marks.Cut;
        group = new Group(solos, outs, outs != 0 ? plain & ViewBands : 0);
        return outs != 0 || solos != 0;
    }

    private static void Put(VisualInstance3D node, in Group group, uint original, uint plain, uint bit)
    {
        uint next = group.Out != 0 ? (plain & ~ViewBands) | bit : plain | bit;
        if (node.Layers != next)
            node.Layers = next;
        if (!WornBy.TryGetValue(node, out var worn))
        {
            WornBy[node] = worn = new Worn();
            WatchExit(node, worn);
        }
        worn.Group = group;
        worn.Original = original;
        worn.Written = next;
        worn.Stamp = _stamp;
    }

    private static bool Wear(VisualInstance3D node, in Marks marks)
    {
        if (!Plan(node, marks, out var group, out uint original, out uint plain))
            return WornBy.ContainsKey(node) && Release(node);

        bool changed = false;
        if (WornBy.TryGetValue(node, out var worn) && worn.Group != group)
        {
            changed |= Drop(worn.Group);
            WornBy.Remove(node);
            UnwatchExit(node, worn);
            worn = null;
        }
        if (worn == null)
        {
            if (!Take(group, out var made))
            {
                if (node.Layers != original)
                    node.Layers = original;
                return changed;
            }
            changed |= made;
        }
        Put(node, group, original, plain, Bits[group].Bit);
        return changed;
    }

    // false once every bit is held
    private static bool Take(Group group, out bool made)
    {
        made = false;
        if (Bits.TryGetValue(group, out var held))
        {
            held.Count++;
            return true;
        }
        uint b = FreeBit(group);
        if (b == 0)
            return false;
        Hold(group, b).Count = 1;
        made = true;
        return true;
    }

    private static uint FreeBit(in Group group)
    {
        uint free = PoolBits & ~_used;
        if (free == 0)
        {
            _crowded = true;
            if (!_warned)
            {
                _warned = true;
                Lumora.Core.Logging.Logger.Warn($"CameraHiding: more than {Capacity} groups of hidden or filmed-alone objects film in the same frame; the rest are filmed by every camera.");
            }
            return 0;
        }
        uint first = group.Out != 0 ? LowBits : HighBits;
        uint pick = (free & first) != 0 ? free & first : free;
        return pick & (~pick + 1);
    }

    private static Held Hold(Group group, uint b)
    {
        var held = new Held { Bit = b };
        Bits[group] = held;
        ByBit[System.Numerics.BitOperations.TrailingZeroCount(b)] = group;
        _used |= b;
        return held;
    }

    private static bool Drop(Group group)
    {
        if (!Bits.TryGetValue(group, out var held) || --held.Count > 0)
            return false;
        Bits.Remove(group);
        _used &= ~held.Bit;
        return true;
    }

    private static bool Release(VisualInstance3D node)
    {
        if (!WornBy.Remove(node, out var worn))
            return false;
        UnwatchExit(node, worn);
        PutBack(node, worn);
        return Drop(worn.Group);
    }

    private static void PutBack(VisualInstance3D node, Worn worn)
    {
        if (GodotObject.IsInstanceValid(node) && node.Layers == worn.Written)
            node.Layers = worn.Original;
    }

    private static void Publish()
    {
        uint eyesDraw = 0;
        foreach (var (group, held) in Bits)
        {
            if (group.Out != 0 && (EyesMask & group.Bands) != 0)
                eyesDraw |= held.Bit;
        }
        Volatile.Write(ref _eyesSkip, _used & ~eyesDraw);
        Interlocked.Increment(ref _version);
    }

    private static void Collect(Node3D root, in Marks marks)
    {
        if (root == null || !GodotObject.IsInstanceValid(root))
            return;
        if (root is VisualInstance3D self)
            Add(self, marks);
        // one native walk for the subtree, not a managed call per child
        foreach (var node in root.FindChildren("*", "VisualInstance3D", true, false))
        {
            if (node is VisualInstance3D visual)
                Add(visual, marks);
        }
    }

    private static void Add(VisualInstance3D node, in Marks marks)
    {
        var had = Found.GetValueOrDefault(node);
        had.Solo |= marks.Solo;
        had.Cut |= marks.Cut;
        had.Out |= marks.Out;
        Found[node] = had;
    }

    // walks every listed subtree once, this is what a list change costs
    private static void Rebuild()
    {
        Roots.Clear();
        for (int i = 0; i < MaxCameras; i++)
        {
            var lister = Listers[i];
            if (lister == null)
                continue;
            ulong me = 1UL << i;
            foreach (var root in lister.Solo)
                Mark(root, lister.Alone ? new Marks { Solo = me } : default);
            foreach (var root in lister.Out)
                Mark(root, lister.Alone ? new Marks { Cut = me } : new Marks { Out = me });
        }

        Found.Clear();
        foreach (var (root, marks) in Roots)
            Collect(root, marks);

        // more groups than bits, the cameras not filming sit out till they film again
        _benched = 0;
        PlanFound();
        Distinct.Clear();
        foreach (var step in Planned)
            Distinct.Add(step.Group);
        _crowded = Distinct.Count > Capacity;
        if (_crowded)
        {
            ulong listed = 0;
            for (int i = 0; i < MaxCameras; i++)
                if (Listers[i] != null)
                    listed |= 1UL << i;
            _benched = _idle & listed;
            if (_benched != 0)
                PlanFound();
        }
        Distinct.Clear();

        // whole table again, a group keeps the bit it had, a new one takes a free one, past the last bit the rest
        // get filmed as if unlisted
        HadBits.Clear();
        foreach (var (group, held) in Bits)
            HadBits[group] = held.Bit;
        Bits.Clear();
        _used = 0;
        foreach (var step in Planned)
        {
            if (!Bits.ContainsKey(step.Group) && HadBits.TryGetValue(step.Group, out var had))
                Hold(step.Group, had);
        }
        foreach (var step in Planned)
        {
            if (!Bits.ContainsKey(step.Group) && FreeBit(step.Group) is var b and not 0)
                Hold(step.Group, b);
        }
        _stamp++;
        foreach (var step in Planned)
        {
            if (Bits.TryGetValue(step.Group, out var held))
            {
                held.Count++;
                Put(step.Node, step.Group, step.Original, step.Plain, held.Bit);
            }
            else if (WornBy.Remove(step.Node, out var lost))
            {
                UnwatchExit(step.Node, lost);
                PutBack(step.Node, lost);
            }
        }
        Gone.Clear();
        foreach (var (node, worn) in WornBy)
        {
            if (worn.Stamp != _stamp)
                Gone.Add(node);
        }
        foreach (var node in Gone)
        {
            if (WornBy.Remove(node, out var worn))
            {
                UnwatchExit(node, worn);
                PutBack(node, worn);
            }
        }
        Arrived.Clear();
        Rounds.Clear();
        _round = 0;
        WatchAdded(Roots.Count > 0);
        Publish();
    }

    private static void PlanFound()
    {
        Planned.Clear();
        foreach (var (node, marks) in Found)
        {
            var settle = Unbenched(marks);
            if (Hooks.EyeViewShadows.IsCopy(node) || Hooks.ViewPoseCopies.SkippedByCameras(node))
                settle.Solo = 0;
            if (Plan(node, settle, out var group, out uint original, out uint plain))
                Planned.Add((node, group, original, plain));
        }
    }

    private static Marks Unbenched(Marks marks)
    {
        marks.Solo &= ~_benched;
        marks.Cut &= ~_benched;
        marks.Out &= ~_benched;
        return marks;
    }

    private static void Mark(Node3D root, Marks marks)
    {
        if (root == null || !GodotObject.IsInstanceValid(root) || marks.Solo == 0 && marks.Cut == 0 && marks.Out == 0)
            return;
        var had = Roots.GetValueOrDefault(root);
        had.Solo |= marks.Solo;
        had.Cut |= marks.Cut;
        had.Out |= marks.Out;
        Roots[root] = had;
    }
}
