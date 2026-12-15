// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// batch stable cards by cell and restore individual renderers in the same frame any card changes - xlinka
internal sealed class ScriptCardBatches
{
    // off, every card draws itself the old way and nothing is watched
    internal static bool On = true;

    // frame metres a cell spans
    private const float CellSize = 3f;
    // seconds a card's look has to hold before a cell takes it
    private const double QuietSeconds = 2.0;
    // godot stops at 256 surfaces a mesh, a cell needing more leaves the rest drawing themselves
    private const int MostSurfaces = 192;
    // cells looked at a frame for cards ready to go in
    private const int ChecksPerFrame = 8;
    // seconds a cell with cards ready waits for the rest of its cards to hold still
    private const double MostWaitSeconds = 8.0;

    internal sealed class Member
    {
        public readonly ScriptNodeCard Card;
        public readonly ScriptGraphNode Node;
        public Batch? Home;
        public (int, int, int) Cell;
        public int Place;
        // drawn by its cell, its own renderers hidden
        public bool In;
        // the last look found something a cell can't draw the same, it draws itself till it changes
        public bool Refused;
        public double ChangedAt;
        public readonly List<Part> Parts = new(2);
        public Action<Slot, Slot>? OnChild;
        public Action<ProceduralMesh>? OnMesh;
        public Action<Slot>? OnSlot;

        public Member(ScriptNodeCard card, ScriptGraphNode node)
        {
            Card = card;
            Node = node;
        }
    }

    internal sealed class Part
    {
        public readonly Slot Chunk;
        public readonly LocalMeshSource Source;
        public readonly MeshRenderer Renderer;
        public bool Hidden;
        public bool Draws;
        public bool Seen;
        // the queue its renderer sorts at, first material's queue plus its order, and the order alone
        public int Sorted;
        public int Order;

        public Part(Slot chunk, LocalMeshSource source, MeshRenderer renderer)
        {
            Chunk = chunk;
            Source = source;
            Renderer = renderer;
        }
    }

    internal sealed class Batch
    {
        public readonly (int, int, int) Cell;
        public readonly List<Member> Members = new();
        // one mesh per queue the cards sort at, a card sorting elsewhere keeps its place in the sort
        public readonly List<Layer> Layers = new(1);
        public bool Shown;
        public bool Due;
        public double ReadySince = double.NaN;

        public Batch((int, int, int) cell)
        {
            Cell = cell;
        }
    }

    internal sealed class Layer
    {
        public readonly int Sorted;
        public int Order;
        public Slot? Slot;
        // what the cell built, the source copies it like any panel chunk's and hands the hook a ready surface set
        public readonly PhosMesh Built = new();
        public LocalMeshSource? Source;
        public MeshRenderer? Renderer;
        public bool Shown;
        public readonly List<ScriptCardBatchMesh.Part> Parts = new();
        public readonly List<int> Maps = new();
        public readonly List<Key> Keys = new();
        public readonly Dictionary<Key, int> KeyOf = new();

        public Layer(int sorted)
        {
            Sorted = sorted;
        }
    }

    internal readonly record struct Key(IAssetProvider<MaterialAsset>? Material, IAssetProvider<MaterialPropertyBlockAsset>? Block, int Priority);

    private readonly NodeBoard _space;
    private readonly Dictionary<(int, int, int), Batch> _batches = new();
    private readonly Queue<Batch> _due = new();
    private Slot? _frame;
    private Slot? _root;
    private int _shown;

    private readonly ScriptCardBatchMesh _filler = new();
    private readonly List<PhosTriangleSubmesh> _order = new();
    private readonly HashSet<(int, Key)> _adding = new();
    private readonly Dictionary<int, int> _addingTo = new();
    private readonly List<Member> _joining = new();

    public ScriptCardBatches(NodeBoard space)
    {
        _space = space;
    }

    public int ShownCells => _shown;

    private double Now => _space.World?.Time.TotalTime ?? 0.0;

    // a card just built, place = where the view last saw it stand
    public void Add(ScriptGraphNode node, ScriptNodeCard card, int place)
    {
        if (!On || card.Batch != null || _space.Frame is not { IsDestroyed: false } frame)
            return;
        if (!ReferenceEquals(frame, _frame))
            Reset(frame);
        var member = new Member(card, node)
        {
            Place = place,
            ChangedAt = Now,
            Cell = CellOf(node, frame),
        };
        member.OnChild = (_, _) => Changed(member);
        member.OnMesh = _ => Changed(member);
        member.OnSlot = _ => Changed(member);
        card.Root.OnChildAdded += member.OnChild;
        card.Root.OnPrepareDestroy += member.OnSlot;
        card.Batch = member;
        Home(member);
    }

    // the card going, retired or rebuilt
    public void Remove(ScriptNodeCard card)
    {
        if (card.Batch is not { } member)
            return;
        card.Batch = null;
        if (member.In && member.Home != null)
            Evict(member.Home);
        Unhide(member);
        Unwatch(member);
        if (member.Home is { } home)
        {
            home.Members.Remove(member);
            Due(home);
        }
        member.Home = null;
    }

    // the view saw the card stand somewhere else
    public void Moved(Member member, int place)
    {
        member.Place = place;
        Changed(member);
        if (_frame is not { IsDestroyed: false } frame)
            return;
        var cell = CellOf(member.Node, frame);
        if (cell == member.Cell)
            return;
        member.Cell = cell;
        if (member.Home is { } home)
        {
            home.Members.Remove(member);
            Due(home);
        }
        member.Home = null;
        Home(member);
    }

    // ticks spent, rebuilds at most one cell and only with room left in the frame's card budget
    public long Update(long room)
    {
        if (!On)
        {
            if (_shown > 0)
            {
                foreach (var batch in _batches.Values)
                    Evict(batch);
            }
            return 0;
        }
        if (_due.Count == 0 || room <= 0)
            return 0;
        long since = Stopwatch.GetTimestamp();
        double now = Now;
        int checks = System.Math.Min(ChecksPerFrame, _due.Count);
        for (int i = 0; i < checks; i++)
        {
            var batch = _due.Dequeue();
            batch.Due = false;
            if (!_batches.TryGetValue(batch.Cell, out var current) || !ReferenceEquals(current, batch))
                continue;
            var work = Work(batch, now);
            if (work == 0)
                continue;
            if (work == 2)
            {
                Rebuild(batch, now);
                if (Work(batch, now) != 0)
                    Due(batch);
                break;
            }
            Due(batch);
        }
        return Stopwatch.GetTimestamp() - since;
    }

    public void Dispose()
    {
        foreach (var batch in _batches.Values)
        {
            Evict(batch);
            foreach (var member in batch.Members)
            {
                Unhide(member);
                Unwatch(member);
                member.Card.Batch = null;
                member.Home = null;
            }
            batch.Members.Clear();
        }
        _batches.Clear();
        _due.Clear();
        if (_root is { IsDestroyed: false })
            _root.Destroy();
        _root = null;
        _frame = null;
        _shown = 0;
    }

    // a graph moved to another frame, every cell starts over under it
    private void Reset(Slot frame)
    {
        var members = new List<Member>();
        foreach (var batch in _batches.Values)
        {
            Evict(batch);
            members.AddRange(batch.Members);
            batch.Members.Clear();
        }
        _batches.Clear();
        _due.Clear();
        if (_root is { IsDestroyed: false })
            _root.Destroy();
        _root = null;
        _frame = frame;
        _shown = 0;
        foreach (var member in members)
        {
            member.Home = null;
            member.Cell = CellOf(member.Node, frame);
            Home(member);
        }
    }

    private void Home(Member member)
    {
        if (!_batches.TryGetValue(member.Cell, out var batch))
        {
            batch = new Batch(member.Cell);
            _batches[member.Cell] = batch;
        }
        batch.Members.Add(member);
        member.Home = batch;
        Due(batch);
    }

    private void Due(Batch batch)
    {
        if (batch.Due)
            return;
        batch.Due = true;
        _due.Enqueue(batch);
    }

    private void Changed(Member member)
    {
        member.ChangedAt = Now;
        member.Refused = false;
        if (member.Home is not { } home)
            return;
        if (member.In)
            Evict(home);
        Due(home);
    }

    // 0 nothing to do, 1 cards waiting to hold still, 2 cards ready to go in. a cell is made again once every card
    // waiting in it has held still, or a while after the first was ready if one never does, not once per card. a
    // wall filling in remade each cell a card at a time and the meshes it threw away pushed a full collection -xlinka
    private static int Work(Batch batch, double now)
    {
        bool ready = false, settling = false;
        foreach (var member in batch.Members)
        {
            if (member.In || member.Refused || member.Card.FollowsCard)
                continue;
            if (now - member.ChangedAt >= QuietSeconds)
                ready = true;
            else
                settling = true;
        }
        if (!ready)
        {
            batch.ReadySince = double.NaN;
            return settling ? 1 : 0;
        }
        if (double.IsNaN(batch.ReadySince))
            batch.ReadySince = now;
        return settling && now - batch.ReadySince < MostWaitSeconds ? 1 : 2;
    }

    // every card of the cell drawing itself again, the cell's mesh hidden till it is made again
    private void Evict(Batch batch)
    {
        if (!batch.Shown)
            return;
        batch.Shown = false;
        _shown--;
        foreach (var layer in batch.Layers)
        {
            layer.Shown = false;
            layer.Renderer?.SetLocallyHiddenMesh(layer.Source);
        }
        foreach (var member in batch.Members)
        {
            if (!member.In)
                continue;
            member.In = false;
            Unhide(member);
        }
        Due(batch);
    }

    private void Rebuild(Batch batch, double now)
    {
        batch.ReadySince = double.NaN;
        foreach (var layer in batch.Layers)
        {
            layer.Parts.Clear();
            layer.Maps.Clear();
            layer.Keys.Clear();
            layer.KeyOf.Clear();
        }
        _joining.Clear();
        foreach (var member in batch.Members)
        {
            if (member.Card.FollowsCard || member.Refused || (!member.In && now - member.ChangedAt < QuietSeconds))
                continue;
            if (!Look(member) || !Fits(member, batch))
            {
                member.Refused = true;
                continue;
            }
            Take(member, batch);
            _joining.Add(member);
        }

        // a cell mesh made this frame starts next frame and its start copies the mesh again without the ready
        // surfaces, so a new one is only filled once it has started and the cards wait for it
        bool waiting = false;
        foreach (var layer in batch.Layers)
        {
            if (layer.Parts.Count > 0 && !EnsureSlot(layer))
                waiting = true;
        }
        if (waiting)
        {
            _joining.Clear();
            foreach (var layer in batch.Layers)
                layer.Parts.Clear();
            Due(batch);
            return;
        }

        bool any = false;
        foreach (var layer in batch.Layers)
        {
            if (layer.Parts.Count == 0)
            {
                if (layer.Shown)
                {
                    layer.Shown = false;
                    layer.Renderer?.SetLocallyHiddenMesh(layer.Source);
                }
                continue;
            }
            Show(layer);
            any = true;
        }
        if (!any)
        {
            if (batch.Shown)
                Evict(batch);
            return;
        }
        if (!batch.Shown)
            _shown++;
        batch.Shown = true;

        foreach (var member in batch.Members)
        {
            bool joins = _joining.Contains(member);
            if (joins)
            {
                member.In = true;
                Hide(member);
            }
            else if (member.In)
            {
                member.In = false;
                Unhide(member);
            }
        }
        _joining.Clear();
        foreach (var layer in batch.Layers)
            layer.Parts.Clear();
    }

    private void Show(Layer layer)
    {
        var renderer = layer.Renderer!;
        _filler.Fill(layer.Built, layer.Parts, layer.Maps, layer.Keys.Count);
        int count = layer.Keys.Count;
        renderer.Materials.EnsureExactCount(count);
        renderer.SurfaceOverrides.EnsureExactCount(count);
        renderer.EnsureExactSurfaceRenderPriorityCount(count);
        for (int i = 0; i < count; i++)
        {
            var key = layer.Keys[i];
            renderer.SetSurfaceRenderPriority(i, key.Priority);
            var material = renderer.Materials.GetElement(i);
            if (!ReferenceEquals(material.Target, key.Material))
                material.Target = key.Material!;
            var block = renderer.SurfaceOverrides.GetElement(i);
            if (!ReferenceEquals(block.Target, key.Block))
                block.Target = key.Block!;
        }
        // a card sorts at its first material's queue plus its order. the layer's first material is its first card
        // part's, so that part's order puts it where every card part in it sorted
        if (renderer.SortingOrder.Value != layer.Order)
            renderer.SortingOrder.Value = layer.Order;
        _order.Clear();
        foreach (var submesh in layer.Built.Submeshes)
        {
            if (submesh is PhosTriangleSubmesh triangles && triangles.IndexCount > 0)
                _order.Add(triangles);
        }
        layer.Source!.SetMesh(layer.Built, _order.Count > 0 ? SurfacePacking.Builder?.Build(layer.Built, _order) : null);
        _order.Clear();
        renderer.SetLocallyHiddenMesh(null);
        // the surface override materials go when the mesh is remade, see DrawBatch.SubmitChanges
        renderer.FlagSurfacesDirty();
        layer.Shown = true;
    }

    // the card's chunks as they draw now. false when one draws in a way a cell can't copy, or nothing draws yet
    private bool Look(Member member)
    {
        var root = member.Card.Root;
        if (root.IsDestroyed || member.Node.IsDestroyed || !root.IsActive)
            return false;
        foreach (var part in member.Parts)
            part.Seen = false;
        bool plain = true;
        plain &= LookAt(member, root.Children);
        plain &= LookAt(member, root.LocalChildren);
        bool draws = false;
        for (int i = member.Parts.Count - 1; i >= 0; i--)
        {
            var part = member.Parts[i];
            draws |= part.Seen && part.Draws;
            if (part.Seen)
                continue;
            Unwatch(member, part);
            member.Parts.RemoveAt(i);
        }
        return plain && draws;
    }

    private bool LookAt(Member member, IReadOnlyList<Slot> children)
    {
        bool plain = true;
        for (int c = 0; c < children.Count; c++)
        {
            var chunk = children[c];
            if (chunk.IsDestroyed || chunk.GetComponent<LocalMeshSource>() is not { } source)
                continue;
            var renderer = chunk.GetComponent<MeshRenderer>();
            if (renderer == null)
                continue;
            var part = Watch(member, chunk, source, renderer);
            part.Seen = true;
            part.Draws = false;
            if (!chunk.IsActive || !renderer.Enabled.Value || source.PhosMesh is not { VertexCount: > 0 } mesh)
                continue;
            if (!PlainRenderer(renderer, part, source))
            {
                plain = false;
                continue;
            }
            int surface = 0;
            foreach (var submesh in mesh.Submeshes)
            {
                if (submesh is not Lumora.Core.Phos.PhosTriangleSubmesh triangles || triangles.IndexCount <= 0)
                    continue;
                if (surface >= renderer.Materials.Count || !PlainMaterial(renderer.Materials.GetElement(surface).Target))
                    plain = false;
                surface++;
            }
            int own = renderer.Materials.Count > 0 ? QueueOf(renderer.Materials.GetElement(0).Target) : -1;
            part.Order = renderer.SortingOrder.Value;
            part.Sorted = (own >= 0 ? own : 0) + part.Order;
            part.Draws = true;
        }
        return plain;
    }

    // the surfaces this card adds to each of the cell's meshes still leave it under godot's ceiling
    private bool Fits(Member member, Batch batch)
    {
        _adding.Clear();
        _addingTo.Clear();
        foreach (var part in member.Parts)
        {
            if (!part.Draws)
                continue;
            var layer = LayerOf(batch, part.Sorted, make: false);
            int surface = 0;
            foreach (var submesh in part.Source.PhosMesh!.Submeshes)
            {
                if (submesh is not Lumora.Core.Phos.PhosTriangleSubmesh triangles || triangles.IndexCount <= 0)
                    continue;
                var key = KeyOf(part.Renderer, surface++);
                if (layer != null && layer.KeyOf.ContainsKey(key))
                    continue;
                if (_adding.Add((part.Sorted, key)))
                    _addingTo[part.Sorted] = _addingTo.GetValueOrDefault(part.Sorted) + 1;
            }
        }
        foreach (var (sorted, adding) in _addingTo)
        {
            int has = LayerOf(batch, sorted, make: false)?.Keys.Count ?? 0;
            if (has + adding > MostSurfaces)
                return false;
        }
        return true;
    }

    private void Take(Member member, Batch batch)
    {
        foreach (var part in member.Parts)
        {
            if (!part.Draws)
                continue;
            var layer = LayerOf(batch, part.Sorted, make: true)!;
            if (layer.Parts.Count == 0)
                layer.Order = part.Order;
            var mesh = part.Source.PhosMesh!;
            int map = layer.Maps.Count;
            int surface = 0;
            foreach (var submesh in mesh.Submeshes)
            {
                if (submesh is not Lumora.Core.Phos.PhosTriangleSubmesh triangles)
                    continue;
                if (triangles.IndexCount <= 0)
                {
                    layer.Maps.Add(-1);
                    continue;
                }
                var key = KeyOf(part.Renderer, surface++);
                if (!layer.KeyOf.TryGetValue(key, out int index))
                {
                    index = layer.Keys.Count;
                    layer.Keys.Add(key);
                    layer.KeyOf[key] = index;
                }
                layer.Maps.Add(index);
            }
            layer.Parts.Add(new ScriptCardBatchMesh.Part(mesh, PlaceOf(part.Chunk), map));
        }
    }

    private static Layer? LayerOf(Batch batch, int sorted, bool make)
    {
        foreach (var layer in batch.Layers)
        {
            if (layer.Sorted == sorted)
                return layer;
        }
        if (!make)
            return null;
        var made = new Layer(sorted);
        batch.Layers.Add(made);
        return made;
    }

    private static Key KeyOf(MeshRenderer renderer, int surface)
    {
        var block = surface < renderer.SurfaceOverrides.Count ? renderer.SurfaceOverrides.GetElement(surface).Target : null;
        return new Key(renderer.Materials.GetElement(surface).Target, block, renderer.GetSurfaceRenderPriority(surface));
    }

    // chunk to frame through the slots between them, never through world space so a far world keeps its precision
    private float4x4 PlaceOf(Slot chunk)
    {
        var frame = _frame!;
        var place = float4x4.Identity;
        for (var slot = chunk; slot != null; slot = slot.Parent)
        {
            if (ReferenceEquals(slot, frame))
                return place;
            place = slot.LocalTransform * place;
        }
        return chunk.GetLocalToSpaceMatrix(frame);
    }

    private static (int, int, int) CellOf(ScriptGraphNode node, Slot frame)
    {
        var slot = node.Slot;
        var at = ReferenceEquals(slot.Parent, frame) ? slot.LocalPosition.Value : frame.GlobalPointToLocal(slot.GlobalPosition);
        float x = MathF.Floor(at.x / CellSize), y = MathF.Floor(at.y / CellSize), z = MathF.Floor(at.z / CellSize);
        const float far = 1e9f;
        if (!(MathF.Abs(x) < far && MathF.Abs(y) < far && MathF.Abs(z) < far))
            return (int.MinValue, 0, 0);
        return ((int)x, (int)y, (int)z);
    }

    // nothing the cell would draw differently. every look the card's renderer or the hook can give a surface of its
    // own, a clip window or stencil in the canvas's own space, and depth writes, keep the card drawing itself
    // a cell mesh also can't keep separate canvas sort origins, so grouped cards must stay individual - xlinka
    private static bool PlainRenderer(MeshRenderer renderer, Part part, LocalMeshSource source)
        => !renderer.IsDestroyed && ReferenceEquals(renderer.Mesh.Target, source) && !renderer.PerSurfaceOrdering
           && renderer.TransparencySortRoot == null
           && !renderer.HasOverlayOrder && renderer.ViewLayers == 0 && !(renderer.MaxViewDistance > 0f) && !renderer.LocalAway
           && renderer.LeadSurfaceSortingOffset == null && renderer.ShadowCastMode.Value == ShadowCastMode.Off
           && (!renderer.IsLocallyHidden || part.Hidden);

    private static bool PlainMaterial(IAssetProvider<MaterialAsset>? material) => material switch
    {
        UIUnlitMaterial unlit => !unlit.IsDestroyed && !unlit.UseClipRect.Value && unlit.ClipOffset.Value == float2.Zero
            && unlit.DepthWrite.Value != ZWrite.On && unlit.StencilCompare.Value == StencilComparison.Always
            && unlit.StencilAction.Value == StencilOperation.Keep,
        UITextMaterial text => !text.IsDestroyed && !text.UseClipRect.Value && text.ClipOffset.Value == float2.Zero
            && text.DepthWrite.Value != ZWrite.On && text.StencilCompare.Value == StencilComparison.Always
            && text.StencilAction.Value == StencilOperation.Keep,
        _ => false,
    };

    private static int QueueOf(IAssetProvider<MaterialAsset>? material)
        => material is { IsAssetAvailable: true } ? material.Asset.RenderQueue : -1;

    // true once the layer's mesh and renderer are there and started
    private bool EnsureSlot(Layer layer)
    {
        if (layer.Slot is { IsDestroyed: false } && layer.Source is { IsDestroyed: false } && layer.Renderer is { IsDestroyed: false })
            return layer.Source.IsStarted;
        if (_root is not { IsDestroyed: false })
            _root = ScriptGraphView.Shared(_frame!.AddLocalSlot("Card Batches"));
        layer.Slot = _root.AddLocalSlot("Card Batch");
        layer.Source = layer.Slot.AttachComponent<LocalMeshSource>();
        layer.Renderer = layer.Slot.AttachComponent<MeshRenderer>();
        layer.Renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        layer.Renderer.Mesh.Target = layer.Source;
        layer.Renderer.SetLocallyHiddenMesh(layer.Source);
        layer.Shown = false;
        return false;
    }

    private Part Watch(Member member, Slot chunk, LocalMeshSource source, MeshRenderer renderer)
    {
        foreach (var part in member.Parts)
        {
            if (ReferenceEquals(part.Chunk, chunk) && ReferenceEquals(part.Source, source) && ReferenceEquals(part.Renderer, renderer))
                return part;
        }
        var made = new Part(chunk, source, renderer);
        source.Regenerated += member.OnMesh;
        chunk.ActiveChanged += member.OnSlot;
        member.Parts.Add(made);
        return made;
    }

    private static void Unwatch(Member member, Part part)
    {
        part.Source.Regenerated -= member.OnMesh;
        part.Chunk.ActiveChanged -= member.OnSlot;
        if (part.Hidden && !part.Renderer.IsDestroyed)
            part.Renderer.SetLocallyHiddenMesh(null);
        part.Hidden = false;
    }

    private static void Unwatch(Member member)
    {
        foreach (var part in member.Parts)
            Unwatch(member, part);
        member.Parts.Clear();
        var root = member.Card.Root;
        root.OnChildAdded -= member.OnChild;
        root.OnPrepareDestroy -= member.OnSlot;
    }

    private static void Hide(Member member)
    {
        foreach (var part in member.Parts)
        {
            if (!part.Draws || part.Renderer.IsDestroyed)
                continue;
            part.Renderer.SetLocallyHiddenMesh(part.Source);
            part.Hidden = true;
        }
    }

    private static void Unhide(Member member)
    {
        foreach (var part in member.Parts)
        {
            if (!part.Hidden)
                continue;
            part.Hidden = false;
            if (!part.Renderer.IsDestroyed)
                part.Renderer.SetLocallyHiddenMesh(null);
        }
    }
}
