// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

internal sealed class ScriptPackUndo : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private readonly record struct Pose(Slot? Parent, float3 Position, floatQ Rotation, float3 Scale, bool Packed);

    private sealed class Change
    {
        public required ScriptGraphNode Node;
        public Pose Before;
        public Pose After;
    }

    private readonly List<Change> _changes = new();
    private readonly LocaleText _step;

    public ScriptPackUndo(LocaleText step)
    {
        _step = step;
    }

    public string Description => _step.Resolve();

    public LocaleText LocalizedDescription => _step;

    public int Count => _changes.Count;

    private static Pose Read(ScriptGraphNode node)
    {
        var slot = node.Slot;
        return new Pose(slot.Parent, slot.LocalPosition.Value, slot.LocalRotation.Value, slot.LocalScale.Value, node.Packed.Value);
    }

    // wraps one change to a node, records nothing if nothing moved
    public void Around(ScriptGraphNode node, Action change)
    {
        var before = Read(node);
        change();
        var after = Read(node);
        if (before != after)
            _changes.Add(new Change { Node = node, Before = before, After = after });
    }

    public bool Undo() => Apply(true);

    public bool Redo() => Apply(false);

    // undone or redone once, a sliced unpack still going stops there
    internal bool Applied { get; private set; }

    public void Retarget(UndoForward forward)
    {
        foreach (var change in _changes)
        {
            change.Node = forward.Live(change.Node)!;
            change.Before = change.Before with { Parent = forward.Live(change.Before.Parent) };
            change.After = change.After with { Parent = forward.Live(change.After.Parent) };
        }
    }

    private bool Apply(bool back)
    {
        Applied = true;
        bool any = false;
        foreach (var change in _changes)
        {
            if (change.Node.IsDestroyed || change.Node.Slot is not { IsDestroyed: false } slot)
                continue;
            var pose = back ? change.Before : change.After;
            try
            {
                if (pose.Parent is { IsDestroyed: false } parent && !ReferenceEquals(slot.Parent, parent))
                    slot.SetParent(parent);
                slot.LocalPosition.Value = pose.Position;
                slot.LocalRotation.Value = pose.Rotation;
                slot.LocalScale.Value = pose.Scale;
                ScriptGraphEditing.SetPacked(change.Node, pose.Packed);
                any = true;
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return any;
    }

    public void OnEvicted()
    {
    }

    public bool ReferencesElement(IWorldElement element)
    {
        foreach (var change in _changes)
        {
            if (ReferenceEquals(change.Node, element) || ReferenceEquals(change.Node.Slot, element))
                return true;
        }
        return false;
    }
}
