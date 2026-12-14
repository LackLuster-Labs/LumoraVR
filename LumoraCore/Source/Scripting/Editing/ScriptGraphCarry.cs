// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// retain the released node's full pose; only the grabbing peer records the move
// nodes released together form one undo step back to their pickup poses - xlinka
public static partial class ScriptGraphEditing
{
    public static readonly LocaleText MoveStep = LocaleText.Keyed("Loom.Undo.Move", "Move Nodes");

    private readonly record struct Pickup(Slot Graph, float3 Position, floatQ Rotation, float3 Scale);

    private sealed class Carries
    {
        public readonly Dictionary<ScriptGraphNode, Pickup> Held = new();
        public readonly List<(ScriptGraphNode Node, Slot Graph, List<IUndoBatch> Records)> Landed = new();
        public bool Queued;
    }

    private static readonly ConditionalWeakTable<World, Carries> CarriesIn = new();

    // local grab, remember where the node sat in its graph for the undo step on release
    internal static void PickedUp(ScriptGraphNode node, Grabbable grab)
    {
        var world = node.World;
        if (world == null || node.IsDestroyed || node.Slot is not { } slot || grab.LastParentRef.Target is not { IsDestroyed: false } graph)
            return;
        var carries = CarriesIn.GetValue(world, static _ => new Carries());
        // a node destroyed while held never gets a release
        List<ScriptGraphNode>? gone = null;
        foreach (var held in carries.Held.Keys)
        {
            if (held.IsDestroyed)
                (gone ??= new List<ScriptGraphNode>()).Add(held);
        }
        if (gone != null)
        {
            foreach (var held in gone)
                carries.Held.Remove(held);
        }
        // recomputed through the hand so bloody rounding creeps in, snap it off so a level upright unscaled node stays exact
        var position = graph.GlobalPointToLocal(slot.GlobalPosition);
        if (MathF.Abs(position.z) < Rounding)
            position.z = 0f;
        var rotation = graph.GlobalRotationToLocal(slot.GlobalRotation);
        if (MathF.Abs(floatQ.Dot(rotation, floatQ.Identity)) > 1f - Rounding)
            rotation = floatQ.Identity;
        var scale = graph.GlobalScaleToLocal(slot.GlobalScale);
        if ((scale - float3.One).Length < Rounding)
            scale = float3.One;
        carries.Held[node] = new Pickup(graph, position, rotation, scale);
        grab.SuppressMoveUndo();
    }

    // pose diffs under this after a round trip through the hand are rounding
    private const float Rounding = 1e-5f;

    // local release, goes in this release's undo step unless it landed back where it was
    internal static void LetGo(ScriptGraphNode node, Grabbable grab)
    {
        var world = node.World;
        if (world == null || !CarriesIn.TryGetValue(world, out var carries) || !carries.Held.Remove(node, out var pickup))
            return;
        // taken by another hand or dropped outside a graph, no landing
        if (node.IsDestroyed || grab.IsGrabbed || node.Slot is not { } slot || slot.Parent is not { } graph)
            return;
        var records = new List<IUndoBatch>();
        try
        {
            if (!ReferenceEquals(pickup.Graph, graph))
                return;
            Settle(slot.LocalPosition, pickup.Position, (a, b) => (a - b).Length < Rounding, records);
            Settle(slot.LocalRotation, pickup.Rotation, (a, b) => MathF.Abs(floatQ.Dot(a, b)) > 1f - Rounding, records);
            Settle(slot.LocalScale, pickup.Scale, (a, b) => (a - b).Length < Rounding, records);
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        if (records.Count == 0)
            return;
        carries.Landed.Add((node, graph, records));
        if (carries.Queued)
            return;
        // releases arrive one at a time, make the step once all are in
        carries.Queued = true;
        world.RunSynchronously(() => RecordLanding(world, carries));
    }

    // a field still at its pickup value give or take rounding snaps back to it exactly and stays out of the step. one
    // that moved goes in
    private static void Settle<T>(Sync<T> field, T before, Func<T, T, bool> same, List<IUndoBatch> records)
    {
        var after = field.Value;
        if (!same(after, before))
        {
            records.Add(new FieldEditUndoBatch(field, before, after, MoveStep));
            return;
        }
        if (!EqualityComparer<T>.Default.Equals(after, before))
            field.Value = before;
    }

    // skip nodes deleted, moved out or in a graph put away since landing, a held Destroy releases nodes first and its
    // own step restores those
    private static void RecordLanding(World world, Carries carries)
    {
        carries.Queued = false;
        var records = new List<IUndoBatch>();
        foreach (var (node, graph, landed) in carries.Landed)
        {
            if (!node.IsDestroyed && ReferenceEquals(node.Slot?.Parent, graph) && graph is { IsDestroyed: false, IsActive: true })
                records.AddRange(landed);
        }
        carries.Landed.Clear();
        if (records.Count > 0)
            InspectorUndo.Record(world, CompositeUndoBatch.Combine(MoveStep, records));
    }
}
