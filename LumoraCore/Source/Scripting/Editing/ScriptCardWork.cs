// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;

namespace Lumora.Core.Scripting;

// spread card/body creation and removal across frames and resolve queued work against current node state - xlinka
internal sealed class ScriptCardWork
{
    // ms a frame for each, always at least one
    private const double HideBudgetMs = 4.0;
    private const double RetireBudgetMs = 6.0;
    private const double FitBudgetMs = 2.0;

    private static readonly long HideTicks = (long)(HideBudgetMs * Stopwatch.Frequency / 1000.0);
    private static readonly long RetireTicks = (long)(RetireBudgetMs * Stopwatch.Frequency / 1000.0);
    private static readonly long FitTicks = (long)(FitBudgetMs * Stopwatch.Frequency / 1000.0);

    private readonly Queue<Slot> _hiding = new();
    private readonly Queue<Slot> _retiring = new();
    private readonly Queue<ScriptGraphNode> _fitting = new();
    private readonly HashSet<ScriptGraphNode> _queued = new();

    public int Retiring => _hiding.Count + _retiring.Count;

    public int Fitting => _fitting.Count;

    private readonly List<MeshRenderer> _renderers = new();

    public void Retire(Slot root)
    {
        if (root == null || root.IsDestroyed)
            return;
        // a lifted card is dark already
        if (_lifted is { IsDestroyed: false } lifted && ReferenceEquals(root.Parent, lifted))
            _retiring.Enqueue(root);
        else
            _hiding.Enqueue(root);
    }

    private Slot? _lifted;

    // every card of a node under the slot, lifted before a delete saves and walks the object. a delete that does not
    // go through gets them built again by the view - xlinka
    internal static void LiftUnder(Slot root)
    {
        if (root.World?.ScriptsIfAny?.Groups.Cards is not { } work)
            return;
        // nodes sit on synced slots, the cards are the local part and stay unwalked
        var pending = new Stack<Slot>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            if (slot.GetComponent<ScriptGraphNode>() is { Group.View: { } view } node && view.CardOf(node) is { } card)
                work.Lift(card);
            foreach (var child in slot.Children)
                pending.Push(child);
        }
    }

    // a card whose node goes with its object comes out from under the node dark and deaf, its canvas and renderers off,
    // so the delete only moves it and the view retires it over the next frames like a packed one. a table's cards
    // taken down inside the delete were most of a three second frame - xlinka
    internal void Lift(ScriptNodeCard card)
    {
        var root = card.Root;
        if (root.IsDestroyed || root.World is not { IsDisposed: false, IsDestroyed: false } world)
            return;
        if (card.Canvas is { IsDestroyed: false } canvas && canvas.Enabled.Value)
            canvas.Enabled.Value = false;
        // a card its cell draws has every renderer it owns in the cell, anything else gets looked for
        if (card.Batch is { In: true } member)
        {
            foreach (var part in member.Parts)
            {
                if (!part.Renderer.IsDestroyed && part.Renderer.Enabled.Value)
                    part.Renderer.Enabled.Value = false;
            }
        }
        else
        {
            root.GetComponentsInChildren(_renderers);
            foreach (var renderer in _renderers)
            {
                if (renderer.Enabled.Value)
                    renderer.Enabled.Value = false;
            }
            _renderers.Clear();
        }
        if (_lifted is not { IsDestroyed: false })
            _lifted = world.RootSlot.AddLocalSlot("Retiring cards");
        root.SetParent(_lifted, preserveGlobalTransform: true);
    }

    // its canvas and chunk renderers switched off, it stops drawing and taking the beam. switching the slot off woke
    // every rect under it, a quarter of a second for a table's cards in one frame -xlinka
    private void Hide(Slot root)
    {
        if (root.IsDestroyed)
            return;
        root.GetComponentsInChildren(_renderers);
        foreach (var renderer in _renderers)
        {
            if (renderer.Enabled.Value)
                renderer.Enabled.Value = false;
        }
        _renderers.Clear();
        if (root.GetComponent<Helio.UI.Canvas>() is { } canvas && canvas.Enabled.Value)
            canvas.Enabled.Value = false;
        _retiring.Enqueue(root);
    }

    public void Fit(ScriptGraphNode node)
    {
        if (node != null && _queued.Add(node))
            _fitting.Enqueue(node);
    }

    public void Tick()
    {
        if (_hiding.Count > 0)
        {
            long start = Stopwatch.GetTimestamp();
            do
                Hide(_hiding.Dequeue());
            while (_hiding.Count > 0 && Stopwatch.GetTimestamp() - start < HideTicks);
        }
        if (_retiring.Count > 0)
        {
            long start = Stopwatch.GetTimestamp();
            do
            {
                var root = _retiring.Dequeue();
                if (!root.IsDestroyed)
                    root.Destroy();
            }
            while (_retiring.Count > 0 && Stopwatch.GetTimestamp() - start < RetireTicks);
        }
        if (_fitting.Count > 0)
        {
            long start = Stopwatch.GetTimestamp();
            do
            {
                var node = _fitting.Dequeue();
                _queued.Remove(node);
                try
                {
                    ScriptGraphEditing.FitNodeBody(node);
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            while (_fitting.Count > 0 && Stopwatch.GetTimestamp() - start < FitTicks);
        }
    }
}
