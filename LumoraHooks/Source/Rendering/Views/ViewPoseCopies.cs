// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core.Components.Avatar;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

// Move copies on the requested view band just before drawing; moving the shared node would affect every view. Skinned meshes follow bones and are excluded. - xlinka
internal sealed class ViewPoseCopies
{
    private const int RescanFrames = 30;
    // materials rechecked every this many frames, poses every frame
    private const int MatchFrames = 5;

    private sealed class Entry
    {
        public ViewCopy Copy = null!;
        public Transform3D Placed;
        public bool HasPlaced;
    }

    private static readonly List<ViewPoseCopies> Live = new();
    private static bool _ticking;

    private readonly Dictionary<MeshInstance3D, Entry> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly List<MeshInstance3D> _drop = new();
    private readonly List<MeshInstance3D> _found = new();
    private Node3D? _root;
    private ViewContext _context;
    private uint _only;
    private uint _seen;
    private System.Func<uint, uint>? _notIn;
    private System.Func<Transform3D?>? _delta;
    private int _rescanIn;
    private int _matchIn;

    public static bool IsCopy(Node node) => ViewCopy.IsCopy(node);

    public static bool SkippedByCameras(VisualInstance3D node) => ViewCopy.SkippedByCameras(node);

    public int Count => _copies.Count;

    // root = the overridden slots node. delta = overridden pose against the real one in world space, read every
    // frame, null keeps the last placing. an instance the contexts views never drew gets no copy
    public void Follow(Node3D root, ViewContext context, System.Func<Transform3D?> delta)
    {
        if (!ReferenceEquals(root, _root) || context != _context)
            Clear();
        _root = root;
        _context = context;
        _only = RenderHelper.OnlyIn(context);
        _seen = RenderHelper.SeenIn(context);
        _notIn = before => RenderHelper.NotIn(context, before);
        _delta = delta;
        if (!Live.Contains(this))
            Live.Add(this);
        _rescanIn = 0;
        if (!_ticking)
        {
            _ticking = true;
            RenderingServer.FramePreDraw += Tick;
        }
    }

    public void Clear()
    {
        Live.Remove(this);
        foreach (var (original, entry) in _copies)
            entry.Copy.Release(original);
        _copies.Clear();
        _root = null;
        _delta = null;
    }

    private static void Tick()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ViewPoseCopies");
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            if (i < Live.Count)
                Live[i].Update();
        }
    }

    private void Update()
    {
        var root = _root;
        if (root == null || !GodotObject.IsInstanceValid(root) || root.IsQueuedForDeletion())
        {
            Clear();
            return;
        }
        bool all = false;
        if (--_rescanIn <= 0)
        {
            _rescanIn = RescanFrames;
            _matchIn = 0;
            all = true;
            Rescan(root);
        }
        bool match = --_matchIn <= 0;
        if (match)
            _matchIn = MatchFrames;

        var delta = _delta?.Invoke();
        _drop.Clear();
        foreach (var (original, entry) in _copies)
        {
            var copy = entry.Copy;
            if (!GodotObject.IsInstanceValid(original) || original.IsQueuedForDeletion()
                || !GodotObject.IsInstanceValid(copy.Instance) || !copy.Keep(original))
            {
                _drop.Add(original);
                continue;
            }
            if (match)
                ViewCopy.Match(original, copy.Instance, all);
            if (!delta.HasValue || !original.IsInsideTree())
                continue;
            var placed = delta.Value * original.GlobalTransform;
            if (entry.HasPlaced && entry.Placed == placed)
                continue;
            entry.Placed = placed;
            entry.HasPlaced = true;
            Place(copy.Instance, placed);
        }
        foreach (var original in _drop)
        {
            if (_copies.Remove(original, out var entry))
                entry.Copy.Release(original);
        }
    }

    // pre-draw node transforms dont flush till next frame, of course godot - xlinka
    // set the node and the renderer now or these copies trail the head by a frame - xlinka
    private static void Place(MeshInstance3D instance, in Transform3D pose)
    {
        instance.GlobalTransform = pose;
        RenderingServer.InstanceSetTransform(instance.GetInstance(), pose);
    }

    private void Rescan(Node3D root)
    {
        _found.Clear();
        if (root is MeshInstance3D self)
            _found.Add(self);
        foreach (var node in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is MeshInstance3D mesh)
                _found.Add(mesh);
        }
        foreach (var mesh in _found)
        {
            if (_copies.ContainsKey(mesh) || ViewCopy.IsCopy(mesh) || EyeViewShadows.IsCopy(mesh) || mesh.Skin != null
                || !mesh.IsInsideTree())
                continue;
            var copy = ViewCopy.Take(mesh, "ViewPoseCopy", _only, _seen, _notIn!, _context == ViewContext.Camera, topLevel: true);
            if (copy == null)
                continue;
            _copies[mesh] = new Entry { Copy = copy };
            ViewCopy.Match(mesh, copy.Instance, true);
            Place(copy.Instance, mesh.GlobalTransform);
        }
        // an instance moved out from under the slot isnt this overrides any more
        _drop.Clear();
        foreach (var original in _copies.Keys)
        {
            if (GodotObject.IsInstanceValid(original) && !ReferenceEquals(original, root) && !root.IsAncestorOf(original))
                _drop.Add(original);
        }
        foreach (var original in _drop)
        {
            if (_copies.Remove(original, out var entry))
                entry.Copy.Release(original);
        }
        _drop.Clear();
    }
}
