// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

public sealed class ScriptGraphView
{
    public const double SignalSeconds = 0.65;

    // metres from a port where hits go to the card, not the wire
    public const float WireEndClear = 0.02f;
    private const float HoverWidth = 1.9f;
    private const float HoverLift = 0.45f;
    private const double SignalGap = 0.09;
    private const int MaxBurst = 3;
    private const int MaxSignals = 256;
    public const double BuildBudgetMs = 6.0;
    // while cards are still building, lay the wires again every N frames, not per card
    private const int FillingWireEvery = 8;
    // wires and card backings a mesh, a change remakes only the meshes it touched
    private const int WiresPerMesh = 256;
    private const int SlabsPerMesh = 256;
    // seconds, wires get relaid this often anyway for ends moved by something this view doesn't see
    private const double WireSweepSeconds = 1.5;
    // a view skipped by the shared budget this many frames builds one card anyway
    private const ulong StarveFrames = 8;
    // a wire fired this many times in a row, each within StreamGap of the last, is streaming
    // it stops after StreamHold with no fire
    private const int StreamRun = 4;
    private const double StreamGap = 0.2;
    private const double StreamHold = 0.4;
    // streaming glow speed, m/s
    private const float StreamSpeed = 1.1f;

    private static readonly long BudgetTicks = (long)(BuildBudgetMs * Stopwatch.Frequency / 1000.0);
    private static readonly ConditionalWeakTable<World, FrameBudget> Budgets = new();

    private sealed class FrameBudget
    {
        public ulong Frame = ulong.MaxValue;
        public long Spent;

        public void Spend(long since) => Spent += Stopwatch.GetTimestamp() - since;
    }

    private readonly NodeBoard _space;
    private readonly List<(ScriptGraphNode Node, int Stamp, string? Fault, bool Rebuild, float Distance)> _due = new();
    private readonly HashSet<ScriptGraphNode> _stalePreviews = new();
    private readonly List<ScriptGraphNode> _byDistance = new();
    private int _waitingCards;
    private readonly Dictionary<ScriptGraphNode, ScriptNodeCard> _cards = new();
    private readonly Dictionary<ScriptGraphNode, ScriptNodePreview> _previews = new();
    private readonly Dictionary<ScriptGraphNode, string> _documentIds = new();
    private int _previewCheck = -1;
    private Lumora.Shading.ShaderPreviewSet? _previewPrograms;
    private Lumora.Core.Components.Assets.ShaderGraphSource? _previewSource;
    private readonly List<ScriptGraphNode> _nodes = new();
    private readonly List<ScriptGraphNode> _gone = new();
    private readonly List<ScriptWireCurve> _curves = new();
    private readonly List<ScriptWireKey> _keys = new();
    private readonly Dictionary<ScriptWireKey, int> _flowWires = new();
    private readonly HashSet<ScriptWireKey> _cutMarks = new();
    private readonly Dictionary<ScriptWireKey, int> _seenCounts = new();
    private readonly List<ScriptWireKey> _goneTraceKeys = new();
    private readonly List<(ScriptWireKey Key, double Start)> _signals = new();
    private readonly List<ScriptWireCurve> _streaks = new();
    private readonly Dictionary<(string Node, string Exit), int> _localTraces = new();
    private object? _localTracesFor;
    private Slot? _wireSlot;
    private UnlitFresnelMaterial? _wireMaterial;
    private readonly List<ScriptWireMesh> _wireParts = new();
    private readonly ScriptMeshChunks<ScriptWireKey, ScriptWireCurve> _wireChunks = new(WiresPerMesh);
    private readonly List<int> _curveHashes = new();
    private int _drawnWires;
    private Slot? _signalSlot;
    private ScriptWireMesh? _signalMesh;
    private int _wireStamp;
    private bool _hasSampledTraces;
    private float3 _wireMin;
    private float3 _wireMax;
    private readonly Dictionary<int, ScriptWireHit> _hovers = new();
    private readonly List<ScriptWireCurve> _hoverCurves = new();
    private readonly List<(float3 Center, float Radius, color Tint)> _hoverBeads = new();
    private Slot? _hoverSlot;
    private ScriptWireMesh? _hoverMesh;
    private Slot? _markSlot;
    private ScriptPulseMesh? _mark;
    private int _hoverStamp;
    private readonly HashSet<ScriptGraphNode> _nodeSet = new();
    // per node of _nodes, in its order, what the frame loop last read off it
    private NodeRead[] _seen = Array.Empty<NodeRead>();
    private readonly Dictionary<ScriptGraphNode, int> _seenAt = new();
    private readonly Dictionary<ScriptWireKey, double> _lastSignal = new();
    private int _nodesVersion = -1;
    private int _shapeStamp;
    private bool _wiresDirty = true;
    private double _wiresAt = double.NegativeInfinity;
    private ulong _builtFrame;
    private readonly Dictionary<ScriptWireKey, (double Last, int Run)> _fireRuns = new();
    private readonly HashSet<ScriptWireKey> _streams = new();
    private readonly List<ScriptWireKey> _streamsGone = new();
    private readonly List<ScriptWireCurve> _streamCurves = new();
    private bool _streamsDirty;
    private Slot? _streamSlot;
    private ScriptWireMesh? _streamMesh;
    private UnlitFresnelMaterial? _streamMaterial;
    private readonly List<ScriptCardSlab> _slabs = new();
    private readonly List<ScriptGraphNode> _slabNodes = new();
    private readonly List<int> _slabHashes = new();
    private Slot? _backingSlot;
    private readonly List<ScriptCardBackings> _backingParts = new();
    private readonly ScriptMeshChunks<ScriptGraphNode, ScriptCardSlab> _slabChunks = new(SlabsPerMesh);
    private int _slabStamp;
    private readonly ScriptCardBatches _batches;
    private readonly ScriptFunctionOffers _offers = new();

    public ScriptGraphView(NodeBoard space)
    {
        _space = space;
        _batches = new ScriptCardBatches(space);
        _world = space.World;
        _builtFrame = space.World?.Time.UpdateIndex ?? 0UL;
        if (_world != null)
            Open.GetOrCreateValue(_world).Add(this);
    }

    // a slot drawing for every card at once, plates, wires, cells. its meshes follow the cards in the frame that
    // moved them so it never glides or latches apart from them, see RenderInPlace -xlinka
    internal static Slot Shared(Slot slot)
    {
        RenderInPlace.Add(slot);
        slot.OnPrepareDestroy += RenderInPlace.Forget;
        return slot;
    }

    public int CardCount => _cards.Count;

    public int WireCount => _drawnWires;

    public int SignalCount => _signals.Count;

    public ScriptNodeCard? CardOf(ScriptGraphNode node) => _cards.TryGetValue(node, out var card) ? card : null;

    public ScriptNodePreview? PreviewOf(ScriptGraphNode node) => _previews.TryGetValue(node, out var preview) ? preview : null;

    public int PreviewCount => _previews.Count;

    // all cards built and all previews compiled
    public bool Settled => _waitingCards == 0 && _stalePreviews.Count == 0;

    public void Update()
    {
        var world = _space.World;
        double now = world?.Time.TotalTime ?? 0.0;
        var budget = BudgetOf(world);
        UpdateStale(now);
        bool listChanged = _nodesVersion != _space.NodeListVersion;
        if (listChanged)
        {
            _nodesVersion = _space.NodeListVersion;
            _nodes.Clear();
            _nodeSet.Clear();
            foreach (var node in _space.NodeList)
            {
                _nodes.Add(node);
                _nodeSet.Add(node);
            }
            ListSeen();
            _wiresDirty = true;
        }

        _due.Clear();
        var shape = new HashCode();
        bool shader = _space.Kind == GraphKind.Shader;
        var frame = _space.Frame;
        bool backingChanged = false;
        for (int i = 0; i < _nodes.Count; i++)
        {
            ref var seen = ref _seen[i];
            var node = seen.Node;
            if (node.IsDestroyed)
                continue;
            string? fault = FaultOf(node, now);
            var card = seen.Card;
            bool hasCard = card != null;
            // a node's place and shape are only read again once its slot was written or it was edited. a node under
            // something else in the frame moves with that, so it is read every frame
            var slot = node.Slot;
            var parent = slot.Parent;
            int layout = card?.LayoutVersion ?? 0;
            if (!seen.Known || !ReferenceEquals(parent, seen.Parent) || slot.PoseWrites != seen.Pose || node.EditVersion != seen.Edit
                || layout != seen.Layout)
            {
                seen.Parent = parent;
                seen.Pose = slot.PoseWrites;
                seen.Edit = node.EditVersion;
                seen.Layout = layout;
                seen.Shape = ShapeOf(node, card);
                seen.Place = card != null ? PlaceKey(node, card) : 0;
                seen.Known = ReferenceEquals(parent, frame);
            }
            shape.Add(seen.Shape);
            if (card != null)
            {
                int place = seen.Place;
                bool moved = card.PlacedKey != 0 && place != card.PlacedKey;
                if (moved)
                    _movedUnseen = true;
                bool switched = card.FollowMotion(moved || node.CardHeld, now);
                backingChanged |= switched;
                if ((switched || _moving.Count > 0) && card.FollowsCard != _moving.ContainsKey(node))
                    Follow(node, card.FollowsCard);
                if (card.Batch is { } batched && (switched || batched.Place != place))
                    _batches.Moved(batched, place);
            }
            if (hasCard)
            {
                // lifted for a delete that never went through, see ScriptCardWork.Lift, so a fresh one is built
                if (!ReferenceEquals(card!.Root.Parent, slot))
                {
                    _due.Add((node, Stamp(node, fault, now), fault, true, 0f));
                    continue;
                }
                // the stamp is only worked out again when something it reads changed, hashing every card's problem
                // lists each frame was a sixth of a big open graph's view -xlinka
                var inputs = shader ? default : InputsOf(node, fault, now);
                if (card!.IsEditing || (!shader && card.Inputs == inputs))
                {
                    card.Refresh();
                    continue;
                }
                int stamp = Stamp(node, fault, now);
                if (card.Stamp == stamp)
                {
                    card.Inputs = inputs;
                    card.Refresh();
                    continue;
                }
                _due.Add((node, stamp, fault, true, 0f));
            }
            else
            {
                // a card not out yet is stamped as it is built, hashing every waiting node's problem lists each
                // frame of a fill cost more than the cards built in it -xlinka
                _due.Add((node, 0, fault, false, 0f));
            }
        }
        if (BuildDue(budget, now))
            _wiresDirty = true;
        long room = BudgetTicks - budget.Spent;
        budget.Spent += _batches.Update(room);
        int shapeStamp = shape.ToHashCode();
        if (shapeStamp != _shapeStamp)
        {
            _shapeStamp = shapeStamp;
            _wiresDirty = true;
        }


        if (listChanged || _cards.Count > _nodes.Count)
        {
            _gone.Clear();
            foreach (var node in _cards.Keys)
            {
                if (node.IsDestroyed || !_nodeSet.Contains(node))
                    _gone.Add(node);
            }
            foreach (var node in _gone)
            {
                UngroupGrab(node);
                Follow(node, false);
                if (!node.IsDestroyed)
                    node.Slot.OnPrepareDestroy -= LiftOnDestroy;
                _batches.Remove(_cards[node]);
                _offers.Forget(node);
                Retire(_cards[node]);
                _cards.Remove(node);
                SeenCard(node, null);
                _stalePreviews.Remove(node);
                if (_previews.Remove(node, out var preview))
                    preview.Destroy();
            }
            if (_gone.Count > 0)
                _wiresDirty = true;
        }

        if (now - _wiresAt >= WireSweepSeconds)
            _wiresDirty = true;
        if (_wiresDirty && (_waitingCards == 0 || _wireSlot == null || (world?.Time.UpdateIndex ?? 0UL) % FillingWireEvery == 0))
        {
            _wiresDirty = false;
            _wiresAt = now;
            UpdateWires();
            backingChanged = true;
        }
        if (backingChanged)
            UpdateBackings();
        UpdateHover();
        UpdateSignals(now);
        UpdateFlashes(now);
        UpdatePreviews(budget);
        UpdateSelection();
    }

    private ScriptFlowFlashes? _flashes;

    internal ScriptFlowFlashes? Flashes => _flashes;

    private void UpdateFlashes(double now)
    {
        if (ScriptFlowFlash.On && _space.Kind == GraphKind.Script)
        {
            (_flashes ??= new ScriptFlowFlashes(_space, this)).Update(now);
            return;
        }
        _flashes?.Dispose();
        _flashes = null;
    }

    // per-frame shared budget, reset on the world's first call each frame
    private static FrameBudget BudgetOf(World? world)
    {
        if (world == null)
            return new FrameBudget();
        var budget = Budgets.GetOrCreateValue(world);
        ulong frame = world.Time.UpdateIndex;
        if (budget.Frame != frame)
        {
            budget.Frame = frame;
            budget.Spent = 0;
        }
        return budget;
    }

    // where a card stands and how big it is, the beam's cells hold till this changes. a card coming is the unplaced
    // list's, not a move
    private int PlaceKey(ScriptGraphNode node, ScriptNodeCard card)
    {
        var place = new HashCode();
        var slot = node.Slot;
        if (ReferenceEquals(slot.Parent, _space.Frame!))
        {
            place.Add(slot.LocalPosition.Value);
            place.Add(slot.LocalRotation.Value);
            place.Add(slot.LocalScale.Value);
        }
        else
        {
            place.Add(slot.GlobalPosition);
            place.Add(slot.GlobalRotation);
            place.Add(slot.GlobalScale.x);
        }
        place.Add(card.Layout.Height);
        return place.ToHashCode() | 1;
    }

    private struct NodeRead
    {
        public ScriptGraphNode Node;
        public ScriptNodeCard? Card;
        public Slot? Parent;
        public int Pose;
        public int Edit;
        public int Layout;
        public int Shape;
        public int Place;
        public bool Known;
    }

    private void ListSeen()
    {
        if (_seen.Length < _nodes.Count)
            _seen = new NodeRead[_nodes.Count];
        else
            Array.Clear(_seen);
        _seenAt.Clear();
        for (int i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            _seen[i] = new NodeRead { Node = node, Card = _cards.TryGetValue(node, out var card) ? card : null };
            _seenAt[node] = i;
        }
    }

    // the node's card came or went, read it all again next frame
    private void SeenCard(ScriptGraphNode node, ScriptNodeCard? card)
    {
        if (!_seenAt.TryGetValue(node, out int at))
            return;
        _seen[at].Card = card;
        _seen[at].Known = false;
    }

    // what moves wire ends = node edits, position, its card and whether the drawer is open
    // a held node moves every frame so its world position counts
    private int ShapeOf(ScriptGraphNode node, ScriptNodeCard? card)
    {
        var shape = new HashCode();
        var slot = node.Slot;
        shape.Add(node.EditVersion);
        if (ReferenceEquals(slot.Parent, _space.Frame!))
        {
            shape.Add(slot.LocalPosition.Value);
            shape.Add(slot.LocalRotation.Value);
            shape.Add(slot.LocalScale.Value);
        }
        else
        {
            shape.Add(slot.GlobalPosition);
            shape.Add(slot.GlobalRotation);
            shape.Add(slot.GlobalScale.x);
        }
        shape.Add(card != null ? RuntimeHelpers.GetHashCode(card) : 0);
        shape.Add(card?.Layout.OptionsOpen == true);
        return shape.ToHashCode();
    }

    private bool BuildDue(FrameBudget budget, double now)
    {
        _waitingCards = _due.Count;
        if (_due.Count == 0)
            return false;
        ulong frame = _space.World?.Time.UpdateIndex ?? 0UL;
        bool starved = frame - _builtFrame >= StarveFrames;
        if (budget.Spent >= BudgetTicks && !starved && !_due.Exists(due => due.Rebuild))
            return false;
        // each distance once, in the frame's space, not twice a comparison through world space
        var space = _space.Frame!;
        var viewer = space.GlobalPointToLocal(Viewer());
        var due = CollectionsMarshal.AsSpan(_due);
        for (int i = 0; i < due.Length; i++)
        {
            var slot = due[i].Node.Slot;
            var at = ReferenceEquals(slot.Parent, space) ? slot.LocalPosition.Value : space.GlobalPointToLocal(slot.GlobalPosition);
            due[i].Distance = float3.DistanceSquared(at, viewer);
        }
        _due.Sort(static (a, b) => a.Rebuild != b.Rebuild ? (a.Rebuild ? -1 : 1) : a.Distance.CompareTo(b.Distance));
        bool first = true;
        bool made = false;
        foreach (var (node, dueStamp, fault, rebuild, _) in _due)
        {
            if (budget.Spent >= BudgetTicks && !(first && (rebuild || starved)))
                break;
            first = false;
            made = true;
            _builtFrame = frame;
            long since = Stopwatch.GetTimestamp();
            int stamp = rebuild ? dueStamp : Stamp(node, fault, now);
            _cards.TryGetValue(node, out var old);
            if (old != null)
                _batches.Remove(old);
            var built = ScriptNodeCard.Build(node, _space.ProblemsOf(node), stamp, fault, old?.Layout.OptionsOpen == true,
                NotesOf(node, now), RunsStale ? StaleNote.Resolve() : null, old, _offers.Of(node, now).Function);
            if (node.CardHeld && !built.FollowsCard)
                built.FollowMotion(true, _space.World?.Time.TotalTime ?? 0.0);
            if (built.FollowsCard != _moving.ContainsKey(node))
                Follow(node, built.FollowsCard);
            if (_space.Kind != GraphKind.Shader)
                built.Inputs = InputsOf(node, fault, now);
            Group(built);
            if (_unplacedSet.Add(node))
                _unplaced.Add(node);
            // the selection pass only walks the cards when the selection moved, a new card takes its tint here
            if (ScriptNodeSelection.Of(_space.World)?.Highlight(node) is > 0f and var amount)
                built.SetHighlight(amount);
            _cards[node] = built;
            if (old == null)
                node.Slot.OnPrepareDestroy += LiftOnDestroy;
            SeenCard(node, built);
            _batches.Add(node, built, PlaceKey(node, built));
            _waitingCards--;
            budget.Spend(since);
        }
        return made;
    }

    // local view point for nearest-first building, the graph's own position with no user
    private float3 Viewer()
    {
        var root = _space.World?.LocalUser?.Root;
        return root != null ? root.HeadPosition : _space.Frame!.GlobalPosition;
    }

    private int _selectionVersion = -1;

    private void UpdateSelection()
    {
        var selection = ScriptNodeSelection.Of(_space.World);
        int version = selection?.VersionNow ?? 0;
        if (version == _selectionVersion)
            return;
        _selectionVersion = version;
        foreach (var (node, card) in _cards)
        {
            float amount = selection?.Highlight(node) ?? 0f;
            if (card.Highlight != amount)
                card.SetHighlight(amount);
        }
    }

    private void UpdatePreviews(FrameBudget budget)
    {
        if (_space.Kind != GraphKind.Shader)
            return;
        var build = _space.LastBuild;
        if (build != null && _space.CheckCount != _previewCheck)
        {
            _documentIds.Clear();
            foreach (var (id, node) in build.Nodes)
                _documentIds[node] = id;
            _previewCheck = _space.CheckCount;
            _previewPrograms = null;
            foreach (var node in _previews.Keys)
                _stalePreviews.Add(node);
        }
        // loose graph given a material through its output well, previews use that materials textures
        var current = _space.ShaderSource is { IsDestroyed: false } live ? live : null;
        if (!ReferenceEquals(current, _previewSource))
        {
            _previewSource = current;
            foreach (var node in _previews.Keys)
                _stalePreviews.Add(node);
        }
        foreach (var node in _nodes)
        {
            if (!_cards.TryGetValue(node, out var card) || !card.Layout.Preview)
            {
                _stalePreviews.Remove(node);
                if (_previews.Remove(node, out var stale))
                    stale.Destroy();
                continue;
            }
            if (!_previews.TryGetValue(node, out var preview))
            {
                preview = ScriptNodePreview.Create(node);
                _previews[node] = preview;
                _stalePreviews.Add(node);
            }
            preview.Place(card.Layout);
        }
        if (build == null || _stalePreviews.Count == 0)
            return;

        var textures = _space.ShaderSource is { IsDestroyed: false } source ? source : null;
        var viewer = Viewer();
        _byDistance.Clear();
        _byDistance.AddRange(_stalePreviews);
        _byDistance.Sort((a, b) => float3.DistanceSquared(a.Slot.GlobalPosition, viewer).CompareTo(float3.DistanceSquared(b.Slot.GlobalPosition, viewer)));
        bool first = true;
        foreach (var node in _byDistance)
        {
            if (!first && budget.Spent >= BudgetTicks)
                break;
            first = false;
            long since = Stopwatch.GetTimestamp();
            _stalePreviews.Remove(node);
            if (_documentIds.TryGetValue(node, out var id) && _previews.TryGetValue(node, out var preview))
            {
                _previewPrograms ??= new Lumora.Shading.ShaderPreviewSet(build.Graph, GraphLanguage.Shader.Registry);
                preview.Show(_previewPrograms.Get(id), textures);
            }
            budget.Spend(since);
        }
    }

    public void Dispose()
    {
        if (_world != null && Open.TryGetValue(_world, out var open))
            open.Remove(this);
        foreach (var grab in _grouped)
        {
            if (!grab.IsDestroyed)
                _world?.GroupInteractionTarget(grab, false);
        }
        _grouped.Clear();
        foreach (var (_, slot) in _moving)
            slot.WorldTransformChanged -= _onMoved;
        _moving.Clear();
        _unplaced.Clear();
        _unplacedSet.Clear();
        _batches.Dispose();
        _flashes?.Dispose();
        _flashes = null;
        foreach (var (node, card) in _cards)
        {
            if (!node.IsDestroyed)
                node.Slot.OnPrepareDestroy -= LiftOnDestroy;
            Retire(card);
        }
        _cards.Clear();
        foreach (var preview in _previews.Values)
            preview.Destroy();
        _previews.Clear();
        _previewPrograms = null;
        foreach (var slot in new[] { _wireSlot, _signalSlot, _hoverSlot, _markSlot, _streamSlot, _backingSlot })
        {
            if (slot != null && !slot.IsDestroyed)
                slot.Destroy();
        }
        _wireSlot = null;
        _wireMaterial = null;
        _wireParts.Clear();
        _wireChunks.Clear();
        _drawnWires = 0;
        _signalSlot = null;
        _signalMesh = null;
        _hoverSlot = null;
        _hoverMesh = null;
        _markSlot = null;
        _mark = null;
        _streamSlot = null;
        _streamMesh = null;
        _streamMaterial = null;
        _backingSlot = null;
        _backingParts.Clear();
        _slabChunks.Clear();
        _streams.Clear();
        _hovers.Clear();
    }

    // the node's slot is going, its card comes out before the slot takes its children with it - xlinka
    private Action<Slot>? _liftOnDestroy;

    private Action<Slot> LiftOnDestroy => _liftOnDestroy ??= slot =>
    {
        // once only, left on the gone slot it held this whole view for anything still holding that slot
        slot.OnPrepareDestroy -= LiftOnDestroy;
        if (slot.GetComponent<ScriptGraphNode>() is { } node && _cards.TryGetValue(node, out var card)
            && _space.World?.ScriptsIfAny is { } scripts)
            scripts.Groups.Cards.Lift(card);
    };

    // hide immediately and release card resources over multiple frames - xlinka
    private void Retire(ScriptNodeCard card)
    {
        if (_space.World?.ScriptsIfAny is { } scripts)
            scripts.Groups.Cards.Retire(card.Root);
        else
            card.Destroy();
    }

    // port wire anchor, world space
    public bool TryPortPoint(ScriptGraphNode node, ScriptCardHandleKind kind, string port, out float3 point)
    {
        point = default;
        if (!_cards.TryGetValue(node, out var card) || !card.Layout.TryAnchor(kind, port, out var anchor))
            return false;
        point = node.Slot.LocalPointToGlobal(ScriptEditorStyle.CanvasToLocal(anchor));
        return true;
    }

    public void SetCutMarks(IReadOnlyCollection<ScriptWireKey>? keys)
    {
        if (_cutMarks.Count > 0 || keys?.Count > 0)
            _wiresDirty = true;
        _cutMarks.Clear();
        if (keys == null)
            return;
        foreach (var key in keys)
            _cutMarks.Add(key);
    }

    // wires the line a to b crosses as seen from eye, world space. cards sit at any depth and angle,
    // so it's judged from the swipe's point of view
    public int WiresCrossing(float3 eye, float3 a, float3 b, float reach, List<ScriptWireKey> into)
    {
        into.Clear();
        var frame = _space.Frame!;
        var look = (a + b) * 0.5f - eye;
        if (look.LengthSquared < 1e-8f)
            return 0;
        look = look.Normalized;
        var side = float3.Cross(look, float3.Up);
        side = side.LengthSquared > 1e-6f ? side.Normalized : float3.Cross(look, float3.Forward).Normalized;
        var up = float3.Cross(side, look);
        if (!Seen(eye, look, side, up, a, out var from) || !Seen(eye, look, side, up, b, out var to))
            return 0;
        for (int i = 0; i < _curves.Count; i++)
        {
            var curve = _curves[i];
            var start = frame.LocalPointToGlobal(ScriptWireMesh.PointOn(curve, 0f));
            // wires past hand reach are skipped however the swipe lines up
            if ((start - eye).Length > reach)
                continue;
            bool had = Seen(eye, look, side, up, start, out var previous);
            for (int step = 1; step < ScriptWireMesh.Rings; step++)
            {
                bool has = Seen(eye, look, side, up, frame.LocalPointToGlobal(ScriptWireMesh.PointOn(curve, step / (float)(ScriptWireMesh.Rings - 1))), out var next);
                if (had && has && Crosses(from, to, previous, next))
                {
                    into.Add(_keys[i]);
                    break;
                }
                previous = next;
                had = has;
            }
        }
        return into.Count;
    }

    // wires within reach of the world line a to b, by their real position, not how they look from anywhere
    public int WiresTouching(float3 a, float3 b, float reach, List<ScriptWireKey> into)
    {
        into.Clear();
        var frame = _space.Frame!;
        var from = frame.GlobalPointToLocal(a);
        var to = frame.GlobalPointToLocal(b);
        float near = frame.GlobalScaleToLocal(reach);
        var pad = new float3(near, near, near);
        var low = Min(from, to) - pad;
        var high = Max(from, to) + pad;
        for (int i = 0; i < _curves.Count; i++)
        {
            var curve = _curves[i];
            ScriptWireMesh.ControlPoints(curve, out var p0, out var p1, out var p2, out var p3);
            var min = Min(Min(p0, p1), Min(p2, p3));
            var max = Max(Max(p0, p1), Max(p2, p3));
            if (max.x < low.x || min.x > high.x || max.y < low.y || min.y > high.y || max.z < low.z || min.z > high.z)
                continue;
            var previous = ScriptWireMesh.PointOn(curve, 0f);
            for (int step = 1; step < ScriptWireMesh.Rings; step++)
            {
                var next = ScriptWireMesh.PointOn(curve, step / (float)(ScriptWireMesh.Rings - 1));
                if (Apart(from, to, previous, next) <= near)
                {
                    into.Add(_keys[i]);
                    break;
                }
                previous = next;
            }
        }
        return into.Count;
    }

    // closest distance between two segments
    private static float Apart(in float3 a0, in float3 a1, in float3 b0, in float3 b1)
    {
        var d1 = a1 - a0;
        var d2 = b1 - b0;
        var r = a0 - b0;
        float aa = float3.Dot(d1, d1);
        float bb = float3.Dot(d2, d2);
        float f = float3.Dot(d2, r);
        float s, t;
        if (aa <= 1e-12f && bb <= 1e-12f)
            return r.Length;
        if (aa <= 1e-12f)
        {
            s = 0f;
            t = System.Math.Clamp(f / bb, 0f, 1f);
        }
        else
        {
            float c = float3.Dot(d1, r);
            if (bb <= 1e-12f)
            {
                t = 0f;
                s = System.Math.Clamp(-c / aa, 0f, 1f);
            }
            else
            {
                float ab = float3.Dot(d1, d2);
                float denominator = aa * bb - ab * ab;
                s = denominator > 1e-12f ? System.Math.Clamp((ab * f - c * bb) / denominator, 0f, 1f) : 0f;
                t = (ab * s + f) / bb;
                if (t < 0f)
                {
                    t = 0f;
                    s = System.Math.Clamp(-c / aa, 0f, 1f);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = System.Math.Clamp((ab - c) / aa, 0f, 1f);
                }
            }
        }
        return (r + d1 * s - d2 * t).Length;
    }

    private static bool Seen(in float3 eye, in float3 look, in float3 side, in float3 up, in float3 point, out float3 seen)
    {
        var to = point - eye;
        float ahead = float3.Dot(to, look);
        if (ahead < 1e-4f)
        {
            seen = default;
            return false;
        }
        seen = new float3(float3.Dot(to, side) / ahead, float3.Dot(to, up) / ahead, 0f);
        return true;
    }

    // reach in metres. nearest wire, never within WireEndClear of a port or over a card, those go to the card
    public bool TryHitWire(float3 rayOrigin, float3 rayDirection, float maxDistance, float reach, out ScriptWireHit hit)
    {
        hit = default;
        var slot = _space.Frame!;
        if (_curves.Count == 0 || slot == null || slot.IsDestroyed)
            return false;
        var origin = slot.GlobalPointToLocal(rayOrigin);
        // one metre of ray in graph space, so distance along it reads in metres
        var step = slot.GlobalPointToLocal(rayOrigin + rayDirection) - origin;
        if (step.LengthSquared < 1e-12f)
            return false;
        float near = slot.GlobalScaleToLocal(reach);
        float clear = slot.GlobalScaleToLocal(WireEndClear);
        var pad = new float3(near, near, near);
        if (!RayBox(origin, step, _wireMin - pad, _wireMax + pad, maxDistance))
            return false;

        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < _curves.Count; i++)
        {
            var curve = _curves[i];
            ScriptWireMesh.ControlPoints(curve, out var p0, out var p1, out var p2, out var p3);
            if (!RayBox(origin, step, Min(Min(p0, p1), Min(p2, p3)) - pad, Max(Max(p0, p1), Max(p2, p3)) + pad, maxDistance))
                continue;
            float gap = float.MaxValue, along = 0f, distance = 0f;
            var point = float3.Zero;
            var previous = ScriptWireMesh.PointOn(curve, 0f);
            for (int sample = 1; sample < ScriptWireMesh.Rings; sample++)
            {
                var next = ScriptWireMesh.PointOn(curve, sample / (float)(ScriptWireMesh.Rings - 1));
                Nearest(origin, step, previous, next, out float s, out float u, out float apart);
                var on = previous + (next - previous) * u;
                if (apart <= near && apart < gap && s <= maxDistance && (on - p0).Length >= clear && (on - p3).Length >= clear)
                {
                    gap = apart;
                    distance = s;
                    point = on;
                    along = (sample - 1 + u) / (ScriptWireMesh.Rings - 1);
                }
                previous = next;
            }
            if (gap >= best || OverCard(point))
                continue;
            best = gap;
            found = true;
            hit = new ScriptWireHit(_keys[i], along, point, distance, rayOrigin + rayDirection * distance);
        }
        return found;
    }

    // null clears the pointer's hover
    public void SetWireHover(int pointer, ScriptWireHit? hit)
    {
        if (hit is { } on)
            _hovers[pointer] = on;
        else
            _hovers.Remove(pointer);
    }

    public ScriptWireKey? HoveredWire(int pointer) => _hovers.TryGetValue(pointer, out var on) ? on.Key : null;

    // closest approach of a ray to a segment, step = one metre
    // s = metres along the ray, u = how far along the segment, apart = the distance there
    private static void Nearest(in float3 origin, in float3 step, in float3 a, in float3 b, out float s, out float u, out float apart)
    {
        var e = b - a;
        var w = origin - a;
        float aa = float3.Dot(step, step);
        float ab = float3.Dot(step, e);
        float bb = float3.Dot(e, e);
        float d = float3.Dot(step, w);
        float f = float3.Dot(e, w);
        float denominator = aa * bb - ab * ab;
        u = denominator > 1e-12f ? System.Math.Clamp((aa * f - ab * d) / denominator, 0f, 1f) : 0f;
        s = MathF.Max(0f, (ab * u - d) / aa);
        u = bb > 1e-12f ? System.Math.Clamp((f + ab * s) / bb, 0f, 1f) : 0f;
        apart = (w + step * s - e * u).Length;
    }

    // point in frame space is on a card or a port dot
    private bool OverCard(in float3 point)
    {
        var world = _space.Frame!.LocalPointToGlobal(point);
        float margin = ScriptEditorStyle.HandleSize * ScriptEditorStyle.CardScale;
        foreach (var (node, card) in _cards)
        {
            if (node.IsDestroyed || node.Slot is not { } slot)
                continue;
            var at = slot.GlobalPointToLocal(world);
            float width = card.Layout.Width * ScriptEditorStyle.CardScale;
            float height = card.Layout.Height * ScriptEditorStyle.CardScale;
            if (MathF.Abs(at.z) <= margin && at.x >= -margin && at.x <= width + margin && at.y <= margin && at.y >= -height - margin)
                return true;
        }
        return false;
    }

    private static bool RayBox(in float3 origin, in float3 step, in float3 min, in float3 max, float maxDistance)
    {
        float near = 0f;
        float far = maxDistance;
        return Slab(origin.x, step.x, min.x, max.x, ref near, ref far) && Slab(origin.y, step.y, min.y, max.y, ref near, ref far)
            && Slab(origin.z, step.z, min.z, max.z, ref near, ref far);
    }

    private static bool Slab(float origin, float step, float min, float max, ref float near, ref float far)
    {
        if (MathF.Abs(step) < 1e-9f)
            return origin >= min && origin <= max;
        float inverse = 1f / step;
        float enter = (min - origin) * inverse;
        float exit = (max - origin) * inverse;
        if (enter > exit)
            (enter, exit) = (exit, enter);
        near = MathF.Max(near, enter);
        far = MathF.Min(far, exit);
        return near <= far;
    }

    private static float3 Min(in float3 a, in float3 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y), MathF.Min(a.z, b.z));

    private static float3 Max(in float3 a, in float3 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y), MathF.Max(a.z, b.z));

    private static bool Crosses(in float3 a, in float3 b, in float3 c, in float3 d)
    {
        float d1 = Side(c, d, a);
        float d2 = Side(c, d, b);
        float d3 = Side(a, b, c);
        float d4 = Side(a, b, d);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    private static float Side(in float3 from, in float3 to, in float3 point)
        => (to.x - from.x) * (point.y - from.y) - (to.y - from.y) * (point.x - from.x);

    internal readonly record struct StampInputs(int Content, int Check, string? Fault, string? Refusal, bool Overview, bool Stale, string Told,
        ScriptFunctionOffers.Offer Offer);

    private StampInputs InputsOf(ScriptGraphNode node, string? fault, double now)
        => new(node.ContentHash(), _space.CheckCount, fault, node.SignatureRefusal, ScriptCardOverview.Shows(node), RunsStale, ToldOf(node, now),
            _offers.Of(node, now));

    private int Stamp(ScriptGraphNode node, string? fault, double now)
    {
        var hash = new HashCode();
        hash.Add(node.ContentHash());
        foreach (var problem in _space.ProblemsOf(node))
            hash.Add(problem);
        foreach (var note in _space.NotesOf(node))
            hash.Add(note);
        hash.Add(node.SignatureRefusal);
        hash.Add(fault);
        hash.Add(ToldOf(node, now));
        hash.Add(_offers.Of(node, now));
        hash.Add(ScriptCardOverview.Shows(node));
        hash.Add(RunsStale);
        // a property's card gets its pull-out chip once the graph has compiled it
        if (_space.Kind == GraphKind.Shader)
            hash.Add(ShaderPropertyLinks.UniformOf(node) != null);
        return hash.ToHashCode();
    }

    public static readonly Localization.LocaleText StaleNote =
        Localization.LocaleText.Keyed("Loom.Card.Stale", "runs its last good version until the problems here are fixed");

    // a script group still running its last good nodes while the ones here have problems or got refused on start. every
    // card shows it since one card holds back the whole group. a good edit on its way in reads stale for a moment so
    // that has to last a while before the cards show it -xlinka
    public bool RunsStale { get; private set; }

    private const double StaleAfterSeconds = 1.0;
    private double _staleSince = double.NaN;

    private void UpdateStale(double now)
    {
        bool behind = _space.Kind == GraphKind.Script && _space.Runtime is { CanRun: true } && (_space.HasProblems || _space.RunsStale);
        if (!behind)
            _staleSince = double.NaN;
        else if (double.IsNaN(_staleSince))
            _staleSince = now;
        RunsStale = behind && (_space.HasProblems || now - _staleSince >= StaleAfterSeconds);
    }

    private IReadOnlyList<string> NotesOf(ScriptGraphNode node, double now)
    {
        // the card already asks for its Function in its own row, notes would only say it twice
        var notes = ScriptCardDrawer.Asks(node) ? System.Array.Empty<string>() : _space.NotesOf(node);
        string told = ToldOf(node, now);
        string apart = _offers.Of(node, now).Note;
        if (node.SignatureRefusal == null && told.Length == 0 && apart.Length == 0)
            return notes;
        var all = new List<string>(notes.Count + 3);
        if (node.SignatureRefusal is { } refusal)
            all.Add("Loom.Card.NotTaken".AsLocale("not taken: {0}", refusal).Resolve());
        if (told.Length > 0)
            all.Add(told);
        // a failed call can give the same message as the check before it ran, dont show it twice
        if (apart.Length > 0 && apart != told)
            all.Add(apart);
        all.AddRange(notes);
        return all;
    }

    private string ToldOf(ScriptGraphNode node, double now)
        => _space.Runtime is { } runtime && runtime.TryGetTold(node.RunId, now, out var message) ? message : string.Empty;

    // this machine's most recent run fault in this node
    private string? FaultOf(ScriptGraphNode node, double now)
        => _space.Runtime is { } runtime && runtime.TryGetFaultMark(node.RunId, now, out var message)
            ? message : null;

    private void UpdateWires()
    {
        _curves.Clear();
        _keys.Clear();
        _curveHashes.Clear();
        _flowWires.Clear();
        _flowSamplesDirty = true;
        _wireMin = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        _wireMax = new float3(float.MinValue, float.MinValue, float.MinValue);
        var hash = new HashCode();
        foreach (var node in _nodes)
        {
            foreach (var wire in node.Inputs)
            {
                if (wire.Node.Target is not { IsDestroyed: false } from || !_cards.ContainsKey(from))
                    continue;
                string port = wire.Port.Value ?? string.Empty;
                if (!TryPortPoint(from, ScriptCardHandleKind.DataOutput, wire.NodePort.Value ?? string.Empty, out var start)
                    || !TryPortPoint(node, ScriptCardHandleKind.DataInput, port, out var end))
                    continue;
                var key = new ScriptWireKey(node, false, port);
                var tint = _cutMarks.Contains(key) ? ScriptEditorStyle.Cut : ScriptEditorStyle.Type(TypeOf(node, port));
                Add(key, start, end, tint, tint, from, node, ref hash);
            }
            foreach (var wire in node.Exits)
            {
                if (wire.Node.Target is not { IsDestroyed: false } to || !_cards.ContainsKey(to))
                    continue;
                string exit = wire.Port.Value ?? string.Empty;
                if (!TryPortPoint(node, ScriptCardHandleKind.FlowOutput, exit, out var start)
                    || !TryPortPoint(to, ScriptCardHandleKind.FlowInput, wire.NodePort.Value ?? string.Empty, out var end))
                    continue;
                var key = new ScriptWireKey(node, true, exit);
                _flowWires[key] = _curves.Count;
                var tint = _cutMarks.Contains(key) ? ScriptEditorStyle.Cut : ScriptEditorStyle.Flow;
                Add(key, start, end, tint, tint, node, to, ref hash);
            }
        }

        int stamp = hash.ToHashCode();
        if (stamp == _wireStamp && _wireSlot is { IsDestroyed: false })
            return;
        _wireStamp = stamp;
        if (_streams.Count > 0)
            _streamsDirty = true;
        EnsureWireMesh();
        _wireChunks.Begin();
        for (int i = 0; i < _curves.Count; i++)
            _wireChunks.Add(_keys[i], _curves[i], _curveHashes[i]);
        _wireChunks.End(_showWires ??= ShowWires);
        _drawnWires = _curves.Count;
    }

    private Action<int, List<ScriptWireCurve>>? _showWires;

    private void ShowWires(int index, List<ScriptWireCurve> wires)
    {
        while (_wireParts.Count <= index)
        {
            var part = _wireSlot!.AddLocalSlot("Wires " + _wireParts.Count);
            var mesh = part.AttachComponent<ScriptWireMesh>();
            Pipe(part, mesh, _wireMaterial!);
            _wireParts.Add(mesh);
        }
        _wireParts[index].SetWires(wires);
    }

    // cards on the move and the slot each is heard on, see Moved
    private readonly Dictionary<ScriptGraphNode, Slot> _moving = new();
    private Action<Slot>? _onMoved;
    private int _movingLaid;

    private void Follow(ScriptGraphNode node, bool on)
    {
        if (!on)
        {
            if (_moving.Remove(node, out var was))
                was.WorldTransformChanged -= _onMoved;
            return;
        }
        if (node.IsDestroyed || node.Slot is not { IsDestroyed: false } slot || _moving.ContainsKey(node))
            return;
        _moving[node] = slot;
        slot.WorldTransformChanged += _onMoved ??= Moved;
    }

    // the laser carry and late drags move a card after Update laid its wires, laid again here before the hooks or they
    // trail the card by a frame. the first card heard does every moved one, the rest find nothing new -xlinka
    private void Moved(Slot _)
    {
        if (_wireSlot is not { IsDestroyed: false } || _space.Frame is not { IsDestroyed: false })
            return;
        var place = new HashCode();
        foreach (var (node, slot) in _moving)
        {
            if (node.IsDestroyed || slot.IsDestroyed)
                continue;
            place.Add(slot.GlobalPosition);
            place.Add(slot.GlobalRotation);
            place.Add(slot.GlobalScale);
        }
        int stamp = place.ToHashCode();
        if (stamp == _movingLaid)
            return;
        _movingLaid = stamp;
        UpdateWires();
    }

    // ray-query only intersected card cells with a full-card fallback while cell positions are stale - xlinka
    private static readonly ConditionalWeakTable<World, List<ScriptGraphView>> Open = new();
    // frame metres round every cell, a port handle stands off its card's edge
    private const float BeamPad = 0.05f;

    private readonly World? _world;
    private int _backingsVersion;
    private readonly ScriptCardCells _beamCells = new();
    private readonly List<ScriptGraphNode> _unplaced = new();
    private readonly HashSet<ScriptGraphNode> _unplacedSet = new();
    private readonly List<ScriptGraphNode> _beamNodes = new();
    private readonly HashSet<Grabbable> _grouped = new();
    private bool _movedUnseen;

    // every card target of every open graph in the world that a ray from the origin out to the distance could reach
    internal static void GatherBeam(World world, in float3 origin, in float3 direction, float distance, float hoverRadius,
        List<Interaction.IInteractionTarget> into)
    {
        if (!Open.TryGetValue(world, out var views))
            return;
        foreach (var view in views)
            view.Gather(origin, direction, distance, hoverRadius, into);
    }

    private void Gather(in float3 origin, in float3 direction, float distance, float hoverRadius, List<Interaction.IInteractionTarget> into)
    {
        if (_cards.Count == 0)
            return;
        if (_movedUnseen || _space.Frame is not { IsDestroyed: false } frame)
        {
            foreach (var node in _cards.Keys)
                AddTargets(node, into);
            return;
        }
        if (_beamCells.Version != _backingsVersion)
            _beamCells.Build(_slabs, _slabNodes, _backingsVersion);
        var scale = frame.GlobalScale;
        float smallest = MathF.Max(1e-6f, MathF.Min(MathF.Abs(scale.x), MathF.Min(MathF.Abs(scale.y), MathF.Abs(scale.z))));
        float pad = BeamPad + hoverRadius / smallest;
        _beamNodes.Clear();
        _beamCells.Gather(frame.GlobalPointToLocal(origin), frame.GlobalDirectionToLocal(direction), distance, pad, _beamNodes);
        foreach (var node in _beamNodes)
        {
            if (!_unplacedSet.Contains(node))
                AddTargets(node, into);
        }
        foreach (var node in _unplaced)
            AddTargets(node, into);
        _beamNodes.Clear();
    }

    private void AddTargets(ScriptGraphNode node, List<Interaction.IInteractionTarget> into)
    {
        if (node.IsDestroyed || !_cards.TryGetValue(node, out var card))
            return;
        if (card.Canvas is { IsDestroyed: false } canvas)
            into.Add(canvas);
        if (node.Slot?.GetComponent<Grabbable>() is { } grab && _grouped.Contains(grab))
            into.Add(grab);
    }

    // the card's canvas comes off the world's beam list as it's built, a grab body once the backings see it
    private void Group(ScriptNodeCard card)
    {
        if (_world != null && card.Canvas is { } canvas)
            _world.GroupInteractionTarget(canvas, true);
    }

    private void GroupGrab(ScriptGraphNode node)
    {
        if (_world != null && node.Slot?.GetComponent<Grabbable>() is { IsDestroyed: false } grab && _grouped.Add(grab))
            _world.GroupInteractionTarget(grab, true);
    }

    private void UngroupGrab(ScriptGraphNode node)
    {
        if (_world != null && node.Slot?.GetComponent<Grabbable>() is { } grab && _grouped.Remove(grab))
            _world.GroupInteractionTarget(grab, false);
    }

    private void UpdateBackings()
    {
        var space = _space.Frame!;
        _slabs.Clear();
        _slabNodes.Clear();
        _slabHashes.Clear();
        var hash = new HashCode();
        _grouped.RemoveWhere(static grab => grab.IsDestroyed);
        foreach (var (node, card) in _cards)
        {
            var slot = node.Slot;
            if (node.IsDestroyed || slot == null || card.Root.IsDestroyed)
                continue;
            GroupGrab(node);
            card.PlacedKey = PlaceKey(node, card);
            var slab = card.SlabOf();
            float3 center;
            floatQ rotation;
            float scale;
            if (ReferenceEquals(slot.Parent, space))
            {
                var size = slot.LocalScale.Value;
                center = slot.LocalPosition.Value + slot.LocalRotation.Value * (slab.Center * size);
                rotation = slot.LocalRotation.Value;
                scale = size.x;
            }
            else
            {
                center = space.GlobalPointToLocal(slot.LocalPointToGlobal(slab.Center));
                rotation = space.GlobalRotation.Inverse * slot.GlobalRotation;
                scale = slot.GlobalScale.x / MathF.Max(1e-6f, space.GlobalScale.x);
            }
            var placed = new ScriptCardSlab(center, rotation, slab.Size * scale, slab.CornerRadius * scale);
            _slabs.Add(placed);
            _slabNodes.Add(node);
            int one = HashCode.Combine(Quantize(placed.Center), Quantize(placed.Rotation * float3.Right), Quantize(placed.Rotation * float3.Up),
                Quantize(new float3(placed.Size.x, placed.Size.y, placed.CornerRadius)));
            _slabHashes.Add(one);
            hash.Add(one);
            hash.Add(card.FollowsCard);
        }
        hash.Add(_slabs.Count);
        _unplaced.Clear();
        _unplacedSet.Clear();
        _movedUnseen = false;
        int stamp = hash.ToHashCode();
        if (stamp != _slabStamp)
            _backingsVersion++;
        if (stamp == _slabStamp && _backingSlot is { IsDestroyed: false })
            return;
        _slabStamp = stamp;
        if (_backingSlot is not { IsDestroyed: false })
        {
            _backingSlot = Shared(space.AddLocalSlot("Card Backings"));
            _backingParts.Clear();
            _slabChunks.Clear();
        }
        _slabChunks.Begin();
        for (int i = 0; i < _slabs.Count; i++)
            if (!_cards[_slabNodes[i]].FollowsCard)
                _slabChunks.Add(_slabNodes[i], _slabs[i], _slabHashes[i]);
        _slabChunks.End(_showSlabs ??= ShowSlabs);
    }

    private Action<int, List<ScriptCardSlab>>? _showSlabs;

    private void ShowSlabs(int index, List<ScriptCardSlab> slabs)
    {
        while (_backingParts.Count <= index)
        {
            var part = _backingSlot!.AddLocalSlot("Card Backings " + _backingParts.Count);
            var backings = part.AttachComponent<ScriptCardBackings>();
            var renderer = part.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = backings;
            renderer.Material.Target = ScriptNodeCard.BackingMaterial(part.World!);
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            _backingParts.Add(backings);
        }
        var batch = _backingParts[index];
        batch.Slot.ActiveSelf.Value = slabs.Count > 0;
        batch.SetSlabs(slabs);
    }

    private void Add(in ScriptWireKey key, float3 start, float3 end, color from, color to, ScriptGraphNode fromNode, ScriptGraphNode toNode, ref HashCode hash)
    {
        var slot = _space.Frame!;
        var a = slot.GlobalPointToLocal(start);
        var b = slot.GlobalPointToLocal(end);
        float width = MathF.Abs(fromNode.Slot.GlobalScale.x) / MathF.Max(1e-6f, MathF.Abs(slot.GlobalScale.x));
        var fromWay = slot.GlobalDirectionToLocal(fromNode.Slot.GlobalRotation * float3.Right);
        var toWay = slot.GlobalDirectionToLocal(toNode.Slot.GlobalRotation * float3.Right);
        var curve = new ScriptWireCurve(a, b, from, to, Width: width, Size: width, FromWay: fromWay, ToWay: toWay);
        _curves.Add(curve);
        _keys.Add(key);
        ScriptWireMesh.ControlPoints(curve, out var p0, out var p1, out var p2, out var p3);
        _wireMin = Min(_wireMin, Min(Min(p0, p1), Min(p2, p3)));
        _wireMax = Max(_wireMax, Max(Max(p0, p1), Max(p2, p3)));
        int one = HashCode.Combine(Quantize(a), Quantize(b), (int)(width * 1000f), Quantize(fromWay), Quantize(toWay), from.GetHashCode(), to.GetHashCode());
        _curveHashes.Add(one);
        hash.Add(one);
    }

    private void UpdateHover()
    {
        _hoverCurves.Clear();
        _hoverBeads.Clear();
        var hash = new HashCode();
        foreach (var (_, on) in _hovers)
        {
            int index = _keys.IndexOf(on.Key);
            if (index < 0)
                continue;
            var curve = _curves[index];
            _hoverCurves.Add(curve with { FromColor = Lift(curve.FromColor), ToColor = Lift(curve.ToColor), Width = curve.Width * HoverWidth });
            // the bead marks where a click adds a relay, material graphs have no relays
            if (_space.Kind == GraphKind.Script)
                _hoverBeads.Add((on.Point, ScriptWireMesh.Radius * 2.6f, ScriptEditorStyle.Snap));
            hash.Add(Quantize(curve.From));
            hash.Add(Quantize(curve.To));
            hash.Add(Quantize(on.Point));
            hash.Add(curve.FromColor.GetHashCode());
        }
        int stamp = _hoverCurves.Count == 0 ? 0 : hash.ToHashCode();
        if (stamp == _hoverStamp)
            return;
        _hoverStamp = stamp;
        if (_hoverCurves.Count == 0)
        {
            foreach (var slot in new[] { _hoverSlot, _markSlot })
            {
                if (slot is { IsDestroyed: false } && slot.ActiveSelf.Value)
                    slot.ActiveSelf.Value = false;
            }
            return;
        }
        if (_hoverSlot is not { IsDestroyed: false } || _hoverMesh == null)
        {
            _hoverSlot = Shared(_space.Frame!.AddLocalSlot("Wire hover"));
            _hoverMesh = _hoverSlot.AttachComponent<ScriptWireMesh>();
            DrawPipe(_hoverSlot, _hoverMesh, false);
        }
        if (_markSlot is not { IsDestroyed: false } || _mark == null)
        {
            _markSlot = Shared(_space.Frame!.AddLocalSlot("Relay mark"));
            _mark = _markSlot.AttachComponent<ScriptPulseMesh>();
            Draw(_markSlot, _mark);
        }
        _hoverSlot.ActiveSelf.Value = true;
        _markSlot.ActiveSelf.Value = true;
        _hoverMesh.SetWires(_hoverCurves);
        _mark.SetBeads(_hoverBeads);
    }

    private static color Lift(color tint) => color.Lerp(tint, new color(1f, 1f, 1f, tint.a), HoverLift);

    private static (int, int, int) Quantize(float3 p) => ((int)MathF.Round(p.x * 5000f), (int)MathF.Round(p.y * 5000f), (int)MathF.Round(p.z * 5000f));

    private static Lumora.Script.ScriptType? TypeOf(ScriptGraphNode node, string input)
    {
        var overload = node.Overload;
        int index = overload?.ConnectableInputIndex(input) ?? -1;
        return index >= 0 ? overload!.Inputs[index].Type : null;
    }

    // counts come from this machine's running copy. zero them before the first publish or the first real run is lost
    private void UpdateSignals(double now)
    {
        var counted = _space.Runtime;
        if (!ReferenceEquals(counted, _localTracesFor))
        {
            _localTracesFor = counted;
            _localTraces.Clear();
            _seenCounts.Clear();
            _signals.Clear();
            // nothing written back, the counts start over with the run
            _flowSamples.Clear();
            _flowSamplesDirty = true;
            if (counted != null)
            {
                var traces = counted.Runner.Compiled.Traces;
                for (int i = 0; i < traces.Count; i++)
                    _localTraces[(traces[i].NodeId, traces[i].Exit)] = i;
                // view was already open when the new runtime started, so its first run counts, unlike history on first open
                if (_hasSampledTraces)
                    foreach (var key in _flowWires.Keys)
                        _seenCounts[key] = 0;
            }
        }

        if (_flowSamplesDirty)
            SampleFlows(counted);
        var samples = CollectionsMarshal.AsSpan(_flowSamples);
        for (int s = 0; s < samples.Length; s++)
        {
            ref var sample = ref samples[s];
            int count = counted != null && sample.Trace >= 0 ? counted.ReadTrace(sample.Trace) : -1;
            if (count < 0)
            {
                if (!sample.HasSeen)
                {
                    sample.Seen = 0;
                    sample.HasSeen = true;
                }
                continue;
            }
            if (!sample.HasSeen)
            {
                // opening a graph with existing history isn't a new run
                sample.Seen = count;
                sample.HasSeen = true;
                continue;
            }
            int fresh = System.Math.Min(count < sample.Seen ? count : count - sample.Seen, MaxBurst);
            sample.Seen = count;
            if (fresh == 0)
                continue;
            var key = sample.Key;
            if (Streams(key, now))
                continue;
            // every frame wires show a steady train SignalGap apart not a pulse per frame. that was hundreds
            // on a busy graph, each its own tube stretch rebuilt and sent every frame, absolute shit -xlinka
            double next = _lastSignal.TryGetValue(key, out double last) ? System.Math.Max(now, last + SignalGap) : now;
            for (int i = 0; i < fresh && _signals.Count < MaxSignals && next - now <= SignalGap * MaxBurst; i++)
            {
                _signals.Add((key, next));
                _lastSignal[key] = next;
                next += SignalGap;
            }
        }

        _hasSampledTraces = true;
        UpdateStreams(now);

        _streaks.Clear();
        for (int i = _signals.Count - 1; i >= 0; i--)
        {
            var (key, start) = _signals[i];
            double t = (now - start) / SignalSeconds;
            if (t > 1.0 || !_flowWires.TryGetValue(key, out int wire))
            {
                _signals.RemoveAt(i);
                continue;
            }
            if (t < 0.0)
                continue;
            float head = (float)t * 1.28f;
            _streaks.Add(_curves[wire] with
            {
                Start = head - 0.28f,
                End = head,
                Pulse = true,
                FromColor = ScriptEditorStyle.Signal,
                ToColor = ScriptEditorStyle.Signal,
            });
        }

        if (_streaks.Count == 0)
        {
            if (_signalMesh?.WireCount > 0)
                _signalMesh.SetWires(_streaks);
            return;
        }
        EnsureSignalMesh();
        _signalMesh!.SetWires(_streaks);
    }

    // true when a wire fires nonstop. those get one glow drawn once and scrolled by its material not a pulse per
    // frame
    // an avatars every frame flows made hundreds of fucking pulses each remade and sent every frame -xlinka
    private bool Streams(in ScriptWireKey key, double now)
    {
        var (last, run) = _fireRuns.TryGetValue(key, out var seen) ? seen : (double.NegativeInfinity, 0);
        run = now - last <= StreamGap ? run + 1 : 1;
        _fireRuns[key] = (now, run);
        if (run < StreamRun)
            return false;
        if (_streams.Add(key))
            _streamsDirty = true;
        return true;
    }

    private void UpdateStreams(double now)
    {
        _streamsGone.Clear();
        foreach (var key in _streams)
        {
            if (!_flowWires.ContainsKey(key) || !_fireRuns.TryGetValue(key, out var fired) || now - fired.Last > StreamHold)
                _streamsGone.Add(key);
        }
        foreach (var key in _streamsGone)
        {
            _streams.Remove(key);
            _streamsDirty = true;
        }
        if (_streamsDirty)
        {
            _streamsDirty = false;
            _streamCurves.Clear();
            foreach (var key in _streams)
            {
                if (_flowWires.TryGetValue(key, out int wire) && wire < _curves.Count)
                    _streamCurves.Add(_curves[wire] with { FromColor = ScriptEditorStyle.Signal, ToColor = ScriptEditorStyle.Signal, Width = _curves[wire].Width * 1.2f });
            }
            if (_streamCurves.Count > 0 || _streamMesh != null)
            {
                EnsureStreamMesh();
                _streamMesh!.SetWires(_streamCurves);
                if (_streamSlot!.ActiveSelf.Value != _streamCurves.Count > 0)
                    _streamSlot.ActiveSelf.Value = _streamCurves.Count > 0;
            }
        }
        if (_streams.Count > 0 && _streamMaterial != null)
            _streamMaterial.MaskTilingOffset.Value = new float2(-(float)(now * StreamSpeed / ScriptWireMesh.StreamSpacing % 1.0), 0f);
    }

    private void EnsureStreamMesh()
    {
        if (_streamSlot != null && !_streamSlot.IsDestroyed && _streamMesh != null)
            return;
        _streamSlot = Shared(_space.Frame!.AddLocalSlot("Streams"));
        _streamMesh = _streamSlot.AttachComponent<ScriptWireMesh>();
        _streamMesh.Lengthwise = true;
        DrawPipe(_streamSlot, _streamMesh, true);
        _streamMaterial = _streamSlot.GetComponent<UnlitFresnelMaterial>();
        // two texels lit and clear, filtered and tiled for a soft glow every StreamSpacing
        var pattern = _streamSlot.AttachComponent<CheckerTextureProvider>();
        pattern.Width.Value = 2;
        pattern.Height.Value = 1;
        pattern.CellSize.Value = 1;
        pattern.ColorA.Value = new color(1f, 1f, 1f, 1f);
        pattern.ColorB.Value = new color(0f, 0f, 0f, 0f);
        pattern.GenerateMipmaps.Value = false;
        if (_streamMaterial != null)
        {
            _streamMaterial.MaskTexture.Target = pattern;
            _streamMaterial.MaskMode.Value = MaskTextureMode.MultiplyAlpha;
        }
    }

    private struct FlowSample
    {
        public ScriptWireKey Key;
        public int Trace;
        public int Seen;
        public bool HasSeen;
    }

    // the flow wires beside their trace slots, laid out again only when the wires or the run change. the frame's read
    // walks these and hashes nothing, a port name hashed four times a wire a frame was a fifth of a big graph's view
    // -xlinka
    private readonly List<FlowSample> _flowSamples = new();
    private bool _flowSamplesDirty = true;

    private void SampleFlows(ScriptGroupRuntime? counted)
    {
        foreach (var sample in _flowSamples)
        {
            if (sample.HasSeen)
                _seenCounts[sample.Key] = sample.Seen;
        }
        _flowSamples.Clear();
        foreach (var (key, _) in _flowWires)
        {
            int trace = counted != null && _localTraces.TryGetValue((key.Owner.RunId, key.Port), out int index) ? index : -1;
            bool has = _seenCounts.TryGetValue(key, out int seen);
            _flowSamples.Add(new FlowSample { Key = key, Trace = trace, Seen = seen, HasSeen = has });
        }
        _goneTraceKeys.Clear();
        foreach (var key in _seenCounts.Keys)
        {
            if (!_flowWires.ContainsKey(key))
                _goneTraceKeys.Add(key);
        }
        foreach (var key in _goneTraceKeys)
        {
            _seenCounts.Remove(key);
            _lastSignal.Remove(key);
            _fireRuns.Remove(key);
            if (_streams.Remove(key))
                _streamsDirty = true;
        }
        _flowSamplesDirty = false;
    }

    // the wire meshes share one material on their parent
    private void EnsureWireMesh()
    {
        if (_wireSlot != null && !_wireSlot.IsDestroyed && _wireMaterial is { IsDestroyed: false })
            return;
        _wireSlot = Shared(_space.Frame!.AddLocalSlot("Wires"));
        _wireMaterial = PipeMaterial(_wireSlot, false);
        _wireSlot.AttachComponent<ScriptWireTarget>().Space = _space;
        _wireParts.Clear();
        _wireChunks.Clear();
    }

    private void EnsureSignalMesh()
    {
        if (_signalSlot != null && !_signalSlot.IsDestroyed && _signalMesh != null)
            return;
        _signalSlot = Shared(_space.Frame!.AddLocalSlot("Signals"));
        _signalMesh = _signalSlot.AttachComponent<ScriptWireMesh>();
        DrawPipe(_signalSlot, _signalMesh, true);
    }

    internal static void DrawPipe(Slot slot, Component mesh, bool pulse = false)
        => Pipe(slot, mesh, PipeMaterial(slot, pulse));

    private static UnlitFresnelMaterial PipeMaterial(Slot slot, bool pulse)
    {
        var material = slot.AttachComponent<UnlitFresnelMaterial>();
        material.UseVertexColor.Value = true;
        // solid type colours stay readable over the world, the dark rim gives the tube contrast and roundness on
        // bright
        // backgrounds without scene lights. only flow glows blend
        material.FresnelExponent.Value = pulse ? 1.4f : 0.5f;
        material.FacingColor.Value = pulse ? new colorHDR(1.8f, 1.8f, 1.8f, 1f) : colorHDR.White;
        material.EdgeColor.Value = pulse ? new colorHDR(1.3f, 1.3f, 1.3f, 0.8f) : new colorHDR(0.06f, 0.06f, 0.06f, 1f);
        material.BlendMode.Value = pulse ? BlendMode.Additive : BlendMode.Opaque;
        return material;
    }

    private static void Pipe(Slot slot, Component mesh, UnlitFresnelMaterial material)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    // unlit, vertex coloured, no shadow, the look of every mesh the editor draws itself
    public static void Draw(Slot slot, Component mesh)
    {
        var material = slot.AttachComponent<UnlitMaterial>();
        material.UseVertexColor.Value = true;
        material.BaseColor.Value = colorHDR.White;
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }
}
