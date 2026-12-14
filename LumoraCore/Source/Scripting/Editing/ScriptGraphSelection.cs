// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

public static partial class ScriptGraphEditing
{
    public static readonly LocaleText DeleteStep = LocaleText.Keyed("Loom.Undo.Delete", "Delete Nodes");

    // a Write Value pointing at its Stored Value counts as wired, that joined the groups too
    public static List<ScriptGraphNode> ConnectedSet(ScriptGraphNode node)
    {
        var set = new List<ScriptGraphNode>();
        if (node == null || node.IsDestroyed)
            return set;
        set.Add(node);
        if (node.Board is not { } space)
            return set;

        var links = new Dictionary<ScriptGraphNode, List<ScriptGraphNode>>();
        void Link(ScriptGraphNode from, ScriptGraphNode? to)
        {
            if (to == null || to.IsDestroyed || ReferenceEquals(from, to) || !ReferenceEquals(to.Board, space))
                return;
            if (!links.TryGetValue(from, out var outward))
                links[from] = outward = new List<ScriptGraphNode>();
            outward.Add(to);
            if (!links.TryGetValue(to, out var inward))
                links[to] = inward = new List<ScriptGraphNode>();
            inward.Add(from);
        }
        foreach (var each in space.Nodes)
        {
            foreach (var wire in each.Inputs)
                Link(each, wire.Node.Target);
            foreach (var wire in each.Exits)
                Link(each, wire.Node.Target);
            foreach (var value in each.Values)
                Link(each, value.Reference.Target as ScriptGraphNode);
        }

        var seen = new HashSet<ScriptGraphNode> { node };
        for (int i = 0; i < set.Count; i++)
        {
            if (!links.TryGetValue(set[i], out var next))
                continue;
            foreach (var other in next)
            {
                if (seen.Add(other))
                    set.Add(other);
            }
        }
        return set;
    }

    public static int DeleteNodes(IEnumerable<ScriptGraphNode> nodes, out string? error)
    {
        error = null;
        var doomed = new HashSet<ScriptGraphNode>();
        World? world = null;
        int held = 0;
        foreach (var node in nodes)
        {
            if (node is not { IsDestroyed: false, World: { } at } || doomed.Contains(node))
                continue;
            world ??= at;
            // release before deleting or the hand shoves it back where it came from when it opens, ffs
            if (node.Slot.GetComponent<Grabbable>() is { IsGrabbed: true } grab)
            {
                if (grab.Grabber is not { } hand || !ReferenceEquals(hand.OwningUser, at.LocalUser))
                {
                    held++;
                    continue;
                }
                hand.Release(grab);
            }
            doomed.Add(node);
        }
        if (world == null)
        {
            error = "those nodes are gone";
            return 0;
        }

        var gone = new List<(Slot Slot, int Nodes)>();
        var groups = new HashSet<Slot>();
        foreach (var node in doomed)
        {
            if (node.ShaderSpace is { } space && IsImplicit(space) && space.Slot?.Parent is { IsRootSlot: false } group
                && space.Nodes.All(doomed.Contains))
            {
                if (groups.Add(group))
                    gone.Add((group, space.Nodes.Count()));
                continue;
            }
            gone.Add((node.Slot, 1));
        }

        int deleted = 0, refused = 0;
        var undo = FindUndo(world);
        using (undo != null ? undo.BeginBatch(DeleteStep) : default)
        {
            foreach (var (slot, count) in gone)
            {
                try
                {
                    if (slot.GetComponent<ScriptGraphNode>() is { } node)
                    {
                        if (DeleteNode(node, out _))
                            deleted += count;
                        else
                            refused += count;
                        continue;
                    }
                    if (undo != null && SlotExistenceUndoBatch.Destroy(world, new[] { slot }) is { } removed)
                        undo.Record(removed);
                    else
                        slot.Destroy();
                    deleted += count;
                }
                catch (UnauthorizedAccessException)
                {
                    refused += count;
                }
            }
        }
        if (refused > 0)
            error = refused == 1 ? "one node is not yours to delete" : $"{refused} nodes are not yours to delete";
        else if (held > 0)
            error = held == 1 ? "one node is in someone else's hand" : $"{held} nodes are in someone else's hands";
        return deleted;
    }

    // not recorded, the callers undo step owns the copies
    public static List<Slot> CopyNodes(IEnumerable<ScriptGraphNode> nodes)
    {
        var sources = new List<Slot>();
        var graphs = new List<Slot>();
        foreach (var node in nodes)
        {
            if (node is { IsDestroyed: false } && node.Place is { IsDestroyed: false } graph && !sources.Contains(node.Slot))
            {
                sources.Add(node.Slot);
                graphs.Add(graph);
            }
        }
        var copies = new List<Slot>();
        if (sources.Count == 0)
            return copies;

        var before = new Dictionary<Slot, HashSet<Slot>>();
        foreach (var graph in graphs)
            before.TryAdd(graph, new HashSet<Slot>(graph.Children));
        List<Slot?> made;
        try
        {
            made = Slot.DuplicateTogether(sources, graphs, preserveGlobalTransform: true);
        }
        catch (UnauthorizedAccessException)
        {
            // a refused copy can leave part of one behind, remove whatever arrived
            foreach (var (graph, had) in before)
            {
                foreach (var child in graph.Children.ToList())
                {
                    if (!had.Contains(child))
                    {
                        try
                        {
                            child.Destroy();
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                    }
                }
            }
            return copies;
        }

        var named = new Dictionary<ScriptGraphSpace, List<ScriptGraphNode>>();
        foreach (var copy in made)
        {
            if (copy == null)
                continue;
            if (copy.GetComponent<ScriptGraphNode>() is { } node && node.ShaderSpace is { } space)
            {
                if (!named.TryGetValue(space, out var list))
                    named[space] = list = new List<ScriptGraphNode>();
                list.Add(node);
            }
            copies.Add(copy);
        }
        // renames need no undo step, undoing the copies takes the names with them
        foreach (var (space, renamed) in named)
            EnsureUniquePropertyNames(space, renamed);
        return copies;
    }
}
