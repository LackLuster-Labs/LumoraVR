// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

// packing changes card visibility and parenting, never execution
// another users held nodes get skipped, under a user root it needs that owner or their consent - xlinka
public static partial class ScriptGraphEditing
{
    // packed node gets no grab body either. a script node's body comes or goes over the next frames, see
    // ScriptCardWork. one going in is switched off at once so nothing grabs a card that's already put away. under a
    // lifted permission scope it's fitted now, the later frames run without that scope -xlinka
    public static void SetPacked(ScriptGraphNode node, bool packed)
    {
        if (node == null || node.IsDestroyed)
            return;
        if (node.Packed.Value != packed)
            node.Packed.Value = packed;
        if (node.ShaderSpace == null && node.World is { } world && Lumora.Warden.PermissionEngine.IsActingAs(null))
        {
            if (packed)
                Stow(node);
            world.Scripts.Groups.Cards.Fit(node);
            return;
        }
        FitNodeBody(node);
    }

    private static void Stow(ScriptGraphNode node)
    {
        if (node.Slot.GetComponent<BoxCollider>() is { } box && box.Enabled.Value)
            box.Enabled.Value = false;
        if (node.Slot.GetComponent<Grabbable>() is { } grab && grab.Enabled.Value)
            grab.Enabled.Value = false;
    }

    public readonly record struct SlotGraphs(List<ScriptGraphNode> Packed, List<ScriptGraphNode> Shown,
        List<ScriptGraphSpace> Parked, List<ScriptGraphSpace> Open)
    {
        public bool AnyPacked => Packed.Count + Parked.Count > 0;
    }

    public static SlotGraphs GraphsUnder(Slot root)
    {
        var graphs = new SlotGraphs(new(), new(), new(), new());
        if (root == null || root.IsDestroyed)
            return graphs;
        foreach (var node in OwnParts.Components<ScriptGraphNode>(root))
        {
            if (node.IsDestroyed || node.ShaderSpace != null)
                continue;
            (node.Packed.Value ? graphs.Packed : graphs.Shown).Add(node);
        }
        // a graph can live under the object, on a material orb of its own, or have no material yet
        var seen = new HashSet<ScriptGraphSpace>();
        void Include(ScriptGraphSpace? graph)
        {
            if (graph is { IsDestroyed: false } && graph.Kind.Value == GraphKind.Shader && seen.Add(graph))
                (graph.Packed.Value ? graphs.Parked : graphs.Open).Add(graph);
        }
        foreach (var graph in OwnParts.Components<ScriptGraphSpace>(root))
            Include(graph);
        foreach (var source in OwnParts.Components<ShaderGraphSource>(root))
            if (!source.IsDestroyed)
                Include(source.Graph.Target);
        return graphs;
    }

    // brings out every card under the slot and opens its material graphs
    public static List<ScriptGraphNode> UnpackAll(Slot root, out string? error)
    {
        error = null;
        var opened = new List<ScriptGraphNode>();
        var world = root?.World;
        if (root == null || root.IsDestroyed || world == null)
        {
            error = "that object is gone";
            return opened;
        }
        var graphs = GraphsUnder(root);
        var undo = FindUndo(world);
        using (undo != null ? undo.BeginBatch(UnpackStep) : default)
        {
            opened = Unpack(graphs.Packed, out error);
            foreach (var graph in graphs.Parked)
            {
                if (ShaderGraphMaterials.SetOpen(graph, true))
                    opened.AddRange(graph.Nodes);
                else
                    error ??= $"you may not open the graph of {graph.Slot.Name.Value}";
            }
        }
        return opened;
    }

    // if the cards would come out where the opener can't see them or too small to read, the whole lot moves to the
    // opener, placed as one
    public static List<ScriptGraphNode> Unpack(IReadOnlyList<ScriptGraphNode> nodes, out string? error)
    {
        error = null;
        var opened = new List<ScriptGraphNode>();
        if (nodes.Count == 0 || nodes[0].World is not { } world)
            return opened;
        var record = new ScriptPackUndo(UnpackStep);
        var live = nodes.Where(node => !node.IsDestroyed && node.Slot is { IsDestroyed: false }).ToList();
        var opener = world.LocalUser?.Root;
        var moves = opener != null ? BringToOpener(live, opener) : null;
        var run = new UnpackRun(world, record, live, moves, opened);
        bool finished = run.Step(live.Count >= SlicedFrom ? SliceTicks : 0);
        if (run.Refused > 0)
            error = Refusal(world, run.RefusedOn, "unpack", run.Refused);
        if (record.Count > 0 || !finished)
            InspectorUndo.Record(world, record);
        if (!finished)
            world.RunOnNextUpdate(run.Continue);
        return opened;
    }

    // a big unpack opens its nodes a 4 ms slice a frame, the first slice right away. a converted table's twelve thousand
    // nodes in one go held the frame over a tenth of a second before a card was even built. still one undo step, an undo
    // or redo of it stops whatever is left - xlinka
    private const int SlicedFrom = 512;
    private static readonly long SliceTicks = System.Diagnostics.Stopwatch.Frequency * 4 / 1000;

    private sealed class UnpackRun
    {
        private readonly World _world;
        private readonly ScriptPackUndo _record;
        private readonly List<ScriptGraphNode> _live;
        private readonly Dictionary<ScriptGraphNode, ScriptGraphPlacement.Frame>? _moves;
        private readonly List<ScriptGraphNode> _opened;
        private int _at;

        public int Refused { get; private set; }
        public Slot? RefusedOn { get; private set; }

        public UnpackRun(World world, ScriptPackUndo record, List<ScriptGraphNode> live,
            Dictionary<ScriptGraphNode, ScriptGraphPlacement.Frame>? moves, List<ScriptGraphNode> opened)
        {
            _world = world;
            _record = record;
            _live = live;
            _moves = moves;
            _opened = opened;
        }

        // true once every node had its turn, none or less runs it to the end
        public bool Step(long ticks)
        {
            long start = ticks > 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            while (_at < _live.Count)
            {
                Open(_live[_at++]);
                if (ticks > 0 && System.Diagnostics.Stopwatch.GetTimestamp() - start >= ticks)
                    break;
            }
            return _at >= _live.Count;
        }

        public void Continue()
        {
            if (_record.Applied || _world.IsDisposed || _world.IsDestroyed)
                return;
            if (!Step(SliceTicks))
                _world.RunOnNextUpdate(Continue);
        }

        private void Open(ScriptGraphNode node)
        {
            if (node.IsDestroyed || node.Slot is not { IsDestroyed: false } slot)
                return;
            bool done = false;
            try
            {
                _record.Around(node, () =>
                {
                    SetPacked(node, false);
                    if (!node.Packed.Value && _moves != null && _moves.TryGetValue(node, out var pose))
                        pose.Apply(slot);
                });
                done = !node.Packed.Value;
            }
            catch (UnauthorizedAccessException)
            {
            }
            if (done)
            {
                _opened.Add(node);
            }
            else
            {
                Refused++;
                RefusedOn ??= slot;
            }
        }
    }

    // one graph's nodes in the plane of its first node, scale and all, with its bounds there
    private sealed class OpenedBlock
    {
        public readonly List<ScriptGraphNode> Nodes = new();
        public readonly float3 Origin;
        public readonly floatQ Rotation;
        public readonly floatQ Inverse;
        public readonly float Size;
        public float Left = float.MaxValue, Right = float.MinValue, Top = float.MinValue, Bottom = float.MaxValue;
        public float X, Y;

        public OpenedBlock(Slot first)
        {
            Origin = first.GlobalPosition;
            Rotation = first.GlobalRotation.Normalized;
            Inverse = Rotation.Inverse;
            float size = first.GlobalScale.x;
            Size = MathF.Abs(size) < 1e-5f ? 1f : size;
        }

        public float Width => Right - Left;

        public float Height => Top - Bottom;

        public float3 Local(Slot slot) => Inverse * (slot.GlobalPosition - Origin) / Size;

        public void Add(ScriptGraphNode node, Dictionary<(NodeOverload?, bool, bool), float2> sizes)
        {
            Nodes.Add(node);
            var at = Local(node.Slot);
            var size = SizeOf(node, sizes);
            Left = MathF.Min(Left, at.x);
            Right = MathF.Max(Right, at.x + size.x * ScriptEditorStyle.CardScale);
            Top = MathF.Max(Top, at.y);
            Bottom = MathF.Min(Bottom, at.y - size.y * ScriptEditorStyle.CardScale);
        }

        // a shut card's size follows its overload, whether it is a material preview and whether it shows a note, so
        // one layout a kind is worked out, not one a node - xlinka
        private static float2 SizeOf(ScriptGraphNode node, Dictionary<(NodeOverload?, bool, bool), float2> sizes)
        {
            var key = (node.Overload, node.ShaderSpace != null, ScriptNodeCard.NoteOf(node).Length > 0);
            if (!sizes.TryGetValue(key, out var size))
            {
                var layout = ScriptCardLayout.For(node, 0);
                size = new float2(layout.Width, layout.Height);
                sizes[key] = size;
            }
            return size;
        }
    }

    // metres between graphs stood side by side, and how tall and wide the wall of them may grow
    private const float WallGap = 0.3f;
    private const float WallAspect = 2f;
    private const float TallestWall = 6f;
    private const float WidestWall = 48f;

    // place only cards being opened, leaving readable cards and disabled objects alone.
    // keep each graph in its own plane and arrange multiple graphs side by side facing the opener - xlinka
    private static Dictionary<ScriptGraphNode, ScriptGraphPlacement.Frame>? BringToOpener(List<ScriptGraphNode> nodes, UserRoot opener)
    {
        var blocks = new List<OpenedBlock>();
        var byHome = new Dictionary<Slot, OpenedBlock>();
        var sizes = new Dictionary<(NodeOverload?, bool, bool), float2>();
        foreach (var node in nodes)
        {
            if (node.Slot is not { IsActive: true } slot)
                continue;
            var home = node.Place ?? slot;
            if (!byHome.TryGetValue(home, out var block))
            {
                block = new OpenedBlock(slot);
                byHome[home] = block;
                blocks.Add(block);
            }
            block.Add(node, sizes);
        }
        if (blocks.Count == 0)
            return null;
        float own = ScriptGraphPlacement.SizeOf(opener);
        bool fine = true;
        foreach (var block in blocks)
        {
            var middle = new float3((block.Left + block.Right) * 0.5f, (block.Top + block.Bottom) * 0.5f, 0f);
            float ratio = MathF.Abs(block.Size) / own;
            if (ratio is < 0.25f or > 4f || !ScriptGraphPlacement.InReach(opener, block.Origin + block.Rotation * (middle * block.Size), block.Rotation, MathF.Abs(block.Size)))
            {
                fine = false;
                break;
            }
        }
        if (fine)
            return null;

        var wall = blocks.Count == 1
            ? new ShaderGraphBuilder.Bounds(blocks[0].Left, blocks[0].Right, blocks[0].Top, blocks[0].Bottom)
            : Shelve(blocks);
        if (blocks.Count == 1)
        {
            blocks[0].X = blocks[0].Left;
            blocks[0].Y = blocks[0].Top;
        }
        var frame = ScriptGraphPlacement.InFrontOf(opener, wall, LowStrip(blocks, wall));
        var moves = new Dictionary<ScriptGraphNode, ScriptGraphPlacement.Frame>();
        foreach (var block in blocks)
        {
            var shift = new float3(block.X - block.Left, block.Y - block.Top, 0f);
            foreach (var node in block.Nodes)
            {
                var at = block.Local(node.Slot) + shift;
                moves[node] = new ScriptGraphPlacement.Frame(frame.Position + frame.Rotation * (at * frame.Scale),
                    (frame.Rotation * (block.Inverse * node.Slot.GlobalRotation)).Normalized, node.Slot.GlobalScale.x / block.Size * frame.Scale);
            }
        }
        return moves;
    }

    // what the opener faces on a wall taller than a room, the cards along its foot, at eye height. the middle of a
    // converted table's sixty metre tall wall was empty air at eye level, nothing in sight right after the unpack -xlinka
    private const float StripHeight = 2.5f;

    private static float2? LowStrip(List<OpenedBlock> blocks, ShaderGraphBuilder.Bounds wall)
    {
        if (wall.Height <= StripHeight)
            return null;
        double sum = 0;
        int count = 0;
        foreach (var block in blocks)
        {
            var shift = new float3(block.X - block.Left, block.Y - block.Top, 0f);
            foreach (var node in block.Nodes)
            {
                var at = block.Local(node.Slot) + shift;
                if (at.y > wall.Bottom + StripHeight)
                    continue;
                sum += at.x;
                count++;
            }
        }
        if (count == 0)
            return null;
        return new float2((float)(sum / count), wall.Bottom + StripHeight * 0.5f);
    }

    // rows of graphs, tallest first, left to right and top down, about twice as wide as tall and widened while it stands
    // taller than a room. bounds of the lot with its top left on the origin
    private static ShaderGraphBuilder.Bounds Shelve(List<OpenedBlock> blocks)
    {
        blocks.Sort(static (a, b) => b.Height != a.Height ? b.Height.CompareTo(a.Height) : b.Nodes.Count.CompareTo(a.Nodes.Count));
        double area = 0;
        float widest = 0f;
        foreach (var block in blocks)
        {
            area += (block.Width + WallGap) * (double)(block.Height + WallGap);
            widest = MathF.Max(widest, block.Width);
        }
        float limit = MathF.Max(widest, (float)System.Math.Sqrt(area * WallAspect));
        float right, bottom;
        while (true)
        {
            float across = 0f, rowTop = 0f, rowHeight = 0f;
            right = 0f;
            foreach (var block in blocks)
            {
                if (across > 0f && across + block.Width > limit)
                {
                    rowTop -= rowHeight + WallGap;
                    across = 0f;
                    rowHeight = 0f;
                }
                block.X = across;
                block.Y = rowTop;
                across += block.Width + WallGap;
                rowHeight = MathF.Max(rowHeight, block.Height);
                right = MathF.Max(right, block.X + block.Width);
            }
            bottom = rowTop - rowHeight;
            if (-bottom <= TallestWall || limit >= WidestWall)
                break;
            limit = MathF.Min(WidestWall, limit * 1.25f);
        }
        return new ShaderGraphBuilder.Bounds(0f, right, 0f, bottom);
    }

    public static string? PackInto(IEnumerable<ScriptGraphNode> nodes, Slot target)
    {
        if (target == null || target.IsDestroyed || target.IsRootSlot || target.World == null)
            return "pick an object to pack into";
        return PackBoards(nodes, target);
    }

    public static string? PackInPlace(IEnumerable<ScriptGraphNode> nodes) => PackBoards(nodes, null);

    private static string? PackBoards(IEnumerable<ScriptGraphNode> nodes, Slot? target)
    {
        var boards = new HashSet<NodeBoard>();
        var going = new List<ScriptGraphNode>();
        var shaders = new List<ScriptGraphSpace>();
        World? world = target?.World;
        foreach (var node in nodes)
        {
            if (node is not { IsDestroyed: false, Board: { IsDestroyed: false } board } || !boards.Add(board))
                continue;
            world ??= board.World;
            if (board.World != world)
                return "those nodes belong to a different world";
            if (board is ScriptGraphSpace.ShaderBoard shader)
                shaders.Add(shader.Space);
            else
                going.AddRange(board.Nodes);
        }
        if (world == null || (going.Count == 0 && shaders.Count == 0))
            return "there are no nodes to pack";
        if (target != null && (going.Any(node => node.Slot == target || target.IsDescendantOf(node.Slot))
            || shaders.Any(graph => graph.Slot == target || target.IsDescendantOf(graph.Slot))))
            return "those nodes cannot pack into themselves";

        var undo = FindUndo(world);
        using (undo != null ? undo.BeginBatch(PackStep) : default)
        {
            string? error = null;
            foreach (var graph in shaders)
            {
                var refused = PackShader(world, graph, target);
                error ??= refused;
            }
            if (going.Count > 0)
            {
                var refused = PutAway(world, going, target ?? MostCommonParent(going), inPlace: target == null);
                error ??= refused;
            }
            return error;
        }
    }

    private static string? PackShader(World world, ScriptGraphSpace graph, Slot? target)
    {
        // the graph holds the wires and the packed switch, cards moved one by one would come off it
        var slot = IsImplicit(graph) && graph.Slot.Parent != target ? graph.Slot.Parent! : graph.Slot;
        bool move = target != null && !OwnParts.IsUnder(slot, target);
        if (move && (slot.IsRootSlot || OwnParts.IsBody(slot) || graph.Slot.Components.Any(c => c != graph)))
            return "use Pack here for a graph sharing its slot with other components";
        var held = graph.Nodes.Select(node => node.Slot.GetComponent<Grabbable>())
            .OfType<Grabbable>().Where(grab => grab.IsGrabbed).ToArray();
        if (held.Any(grab => grab.Grabber is not { } hand || !ReferenceEquals(hand.OwningUser, world.LocalUser)))
            return "one node is in someone else's hand";
        foreach (var grab in held)
        {
            grab.Grabber?.Release(grab);
            if (grab.IsGrabbed)
                return "release the card before packing its graph";
        }
        var change = move ? SlotTransformUndoBatch.Begin(slot, PackStep) : null;
        if (move && !slot.TrySetParent(target!, preserveGlobalTransform: true))
            return Refusal(world, target, "pack", 1);
        var transform = change?.Commit();
        if (!ShaderGraphMaterials.SetOpen(graph, false))
        {
            transform?.Undo();
            return Refusal(world, graph.Slot, "pack", 1);
        }
        if (transform != null)
            InspectorUndo.Record(world, transform);
        return null;
    }

    private static Slot? MostCommonParent(List<ScriptGraphNode> going)
    {
        var counts = new Dictionary<Slot, int>();
        foreach (var node in going)
        {
            if (node.Place is { IsRootSlot: false } place)
                counts[place] = counts.GetValueOrDefault(place) + 1;
        }
        Slot? most = null;
        int best = 0;
        foreach (var (slot, count) in counts)
        {
            if (count > best)
            {
                best = count;
                most = slot;
            }
        }
        return most;
    }

    // copied wires do not authorize taking nodes from another object
    // an unpacked card may return to the object it was packed into - xlinka
    private static bool Gathers(ScriptGraphNode node, Slot under, bool inPlace)
    {
        bool onObject = false;
        for (var at = node.Place; at != null && !at.IsRootSlot; at = at.Parent)
        {
            bool body = OwnParts.IsBody(at);
            if (!body && !ObjectBoundary.IsObjectRoot(at))
                continue;
            if (OwnParts.IsUnder(under, at))
                return true;
            onObject = true;
            if (body)
                break;
        }
        return !onObject || (!inPlace && !node.Packed.Value);
    }

    // one undo step. a node held by another user is skipped and reported
    private static string? PutAway(World world, List<ScriptGraphNode> nodes, Slot? under, bool inPlace)
    {
        var record = new ScriptPackUndo(PackStep);
        int held = 0, refused = 0;
        Slot? refusedOn = null;
        foreach (var node in nodes)
        {
            if (node.Slot.GetComponent<Grabbable>() is { IsGrabbed: true } grab)
            {
                if (grab.Grabber is not { } hand || !ReferenceEquals(hand.OwningUser, world.LocalUser))
                {
                    held++;
                    continue;
                }
                hand.Release(grab);
            }
            // a refused move or write leaves things as they were with no bloody throw, so read the result back. a
            // node refused the move and packed where it stood reads as done -xlinka
            bool done = true;
            try
            {
                record.Around(node, () =>
                {
                    if (under != null && !ReferenceEquals(node.Slot.Parent, under) && Gathers(node, under, inPlace))
                        done = node.Slot.TrySetParent(under, preserveGlobalTransform: true);
                    if (done)
                    {
                        SetPacked(node, true);
                        done = node.Packed.Value;
                    }
                });
            }
            catch (UnauthorizedAccessException)
            {
                done = false;
            }
            if (!done)
            {
                refused++;
                refusedOn ??= under ?? node.Slot;
            }
        }
        if (record.Count > 0)
            InspectorUndo.Record(world, record);
        if (refused > 0)
            return Refusal(world, refusedOn, "pack", refused);
        if (held > 0)
            return held == 1 ? "one node is in someone else's hand" : $"{held} nodes are in someone else's hands";
        return null;
    }

    // under another users root with no consent, return the ask-first message not a bare refusal
    private static string Refusal(World world, Slot? on, string what, int count)
    {
        if (SessionEditConsent.PersonOf(on, world.LocalUser) is { } person && !SessionEditConsent.Allows(person, world.LocalUser))
            return EditConsentLocale.ReadOnlyTip(person.UserName.Value ?? "someone").Resolve();
        return count == 1 ? $"you may not {what} one of those nodes" : $"you may not {what} {count} of those nodes";
    }

    // unpack from a flow. no undo step here, the caller records its own
    internal static int UnpackFor(ScriptContext ctx, Slot? root) => SetPackedFor(ctx, root, false);

    internal static int PackFor(ScriptContext ctx, Slot? root) => SetPackedFor(ctx, root, true);

    private static int SetPackedFor(ScriptContext ctx, Slot? root, bool packed)
    {
        if (!ScriptReads.Reached(ctx, root, "slot"))
            return 0;
        var graphs = GraphsUnder(root);
        int count = 0;
        foreach (var node in packed ? graphs.Shown : graphs.Packed)
        {
            ScriptWrites.Write(ctx, node.Packed, packed);
            if (node.Packed.Value == packed)
            {
                FitNodeBody(node);
                count++;
            }
        }
        foreach (var graph in packed ? graphs.Open : graphs.Parked)
        {
            // a material can point outside this tree, a flow only gets the cards under the slot it was given
            if (!OwnParts.IsUnder(graph.Slot, root) || graph.Nodes.Any(n => n.Slot.GetComponent<Grabbable>()?.IsGrabbed == true))
                continue;
            ScriptWrites.Write(ctx, graph.Packed, packed);
            if (graph.Packed.Value == packed)
                count += graph.Nodes.Count();
        }
        return count;
    }
}
