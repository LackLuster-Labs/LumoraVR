// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

internal sealed class ScriptMergeUndo : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private sealed class Move
    {
        public ScriptGraphNode Node = null!;
        public bool Held;
        public float3 Position;
        public floatQ Rotation;
        public float3 Scale;
    }

    private const string PutAwayRefused = "those groups cannot join: you may not put the other group away";

    private ScriptGraphSpace _into;
    private ScriptGraphSpace _from;
    private Slot _group;
    private readonly List<Move> _moves = new();
    private List<IUndoBatch> _renames = new();
    private SlotExistenceUndoBatch? _parked;

    private ScriptMergeUndo(ScriptGraphSpace into, ScriptGraphSpace from, Slot group)
    {
        _into = into;
        _from = from;
        _group = group;
    }

    public string Description => ScriptGraphEditing.JoinStep.Resolve();

    public LocaleText LocalizedDescription => ScriptGraphEditing.JoinStep;

    // null with a reason when any node can't move, nothing has changed then
    public static ScriptMergeUndo? Take(ScriptGraphSpace into, ScriptGraphSpace from, out string? error)
    {
        var world = into.World;
        var group = from.Slot?.Parent;
        if (world == null || group == null || group.IsRootSlot || into.Slot == null)
        {
            error = "those groups cannot join";
            return null;
        }
        var merge = new ScriptMergeUndo(into, from, group);
        error = merge.Refusal(from.Nodes);
        if (error != null)
            return null;
        if (!group.MayDestroy())
        {
            error = PutAwayRefused;
            return null;
        }

        merge.TakeIn();
        merge._parked = SlotExistenceUndoBatch.Destroy(world, new[] { group });
        if (merge._parked == null)
        {
            merge.TakeBack();
            error = PutAwayRefused;
            return null;
        }
        return merge;
    }

    // the emptied group is really deleted, its undo rebuilds it and Retarget hands this step the rebuilt group and space
    // before the nodes go back into it -xlinka
    public bool Undo()
    {
        if (_parked == null || _into.IsDestroyed || Tangled())
            return false;
        var back = new List<ScriptGraphNode>();
        foreach (var move in _moves)
        {
            if (!move.Node.IsDestroyed && ReferenceEquals(move.Node.ShaderSpace, _into))
                back.Add(move.Node);
        }
        if (NodeRefusal(back) != null || !_parked.Undo())
            return false;
        if (_from.IsDestroyed || _group.IsDestroyed)
            return false;
        TakeBack();
        return true;
    }

    public bool Redo()
    {
        if (_parked == null || _into.IsDestroyed || _from.IsDestroyed || _group.IsDestroyed || Refusal(_from.Nodes) != null)
            return false;
        TakeIn();
        return _parked.Redo();
    }

    public void OnEvicted() => _parked?.OnEvicted();

    public void Forget()
    {
        try
        {
            _parked?.OnEvicted();
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Retarget(UndoForward forward)
    {
        _into = forward.Live(_into)!;
        _from = forward.Live(_from)!;
        _group = forward.Live(_group)!;
        foreach (var move in _moves)
            move.Node = forward.Live(move.Node)!;
        _parked?.Retarget(forward);
        foreach (var rename in _renames)
            (rename as IUndoRetarget)?.Retarget(forward);
    }

    public bool ReferencesElement(IWorldElement element)
    {
        if (element is not Slot slot)
            return false;
        if (UndoTargets.Touches(_group, slot) || UndoTargets.Touches(_into.Slot, slot))
            return true;
        foreach (var move in _moves)
        {
            if (UndoTargets.Touches(move.Node.Slot, slot))
                return true;
        }
        return false;
    }

    private void TakeIn()
    {
        _moves.Clear();
        var into = _into.Slot;
        foreach (var node in new List<ScriptGraphNode>(_from.Nodes))
        {
            var slot = node.Slot;
            var grab = HeldGrab(node);
            _moves.Add(new Move
            {
                Node = node,
                Held = grab != null,
                Position = slot.LocalPosition.Value,
                Rotation = slot.LocalRotation.Value,
                Scale = slot.LocalScale.Value,
            });
            if (grab != null)
            {
                grab.LastParentRef.Target = into;
                _into.NoteHeld(node);
                continue;
            }
            slot.SetParent(into, preserveGlobalTransform: true);
        }
        var came = new List<ScriptGraphNode>(_moves.Count);
        foreach (var move in _moves)
            came.Add(move.Node);
        _renames = ScriptGraphEditing.EnsureUniquePropertyNames(_into, came);
    }

    private void TakeBack()
    {
        for (int i = _renames.Count - 1; i >= 0; i--)
        {
            try
            {
                _renames[i].Undo();
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        _renames.Clear();
        var from = _from.Slot;
        for (int i = _moves.Count - 1; i >= 0; i--)
        {
            var move = _moves[i];
            var node = move.Node;
            var slot = node.Slot;
            if (node.IsDestroyed || slot == null || !ReferenceEquals(node.ShaderSpace, _into))
                continue;
            if (HeldGrab(node) is { } grab)
            {
                grab.LastParentRef.Target = from;
                _from.NoteHeld(node);
                continue;
            }
            // held when it came over, so it never had a place in the old graph
            if (move.Held)
            {
                slot.SetParent(from, preserveGlobalTransform: true);
                continue;
            }
            slot.SetParent(from, preserveGlobalTransform: false);
            slot.LocalPosition.Value = move.Position;
            slot.LocalRotation.Value = move.Rotation;
            slot.LocalScale.Value = move.Scale;
        }
    }

    private string? NodeRefusal(IEnumerable<ScriptGraphNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (!MayMove(node))
                return $"those groups cannot join: you may not move {node.Title}";
        }
        return null;
    }

    private string? Refusal(IEnumerable<ScriptGraphNode> nodes)
    {
        if (NodeRefusal(nodes) is { } refused)
            return refused;
        var group = _group;
        if (!group.ParentSlotRef.IsWriteAllowed() || !group.ActiveSelf.IsWriteAllowed() || !group.LocalPosition.IsWriteAllowed()
            || !group.LocalRotation.IsWriteAllowed() || !group.LocalScale.IsWriteAllowed())
            return PutAwayRefused;
        return null;
    }

    // checks slot name too. parent and pose of an unheld node pass the local gate for any user like a grab would, but
    // the host only takes a move from a non-holder with edit rights on the slot
    private static bool MayMove(ScriptGraphNode node)
    {
        var slot = node.Slot;
        if (slot == null || slot.IsDestroyed)
            return false;
        if (HeldGrab(node) is { } grab)
            return grab.LastParentRef.IsWriteAllowed();
        return slot.Name.IsWriteAllowed() && slot.ParentSlotRef.IsWriteAllowed() && slot.LocalPosition.IsWriteAllowed()
            && slot.LocalRotation.IsWriteAllowed() && slot.LocalScale.IsWriteAllowed();
    }

    private static Grabbable? HeldGrab(ScriptGraphNode node)
        => node.Slot?.GetComponent<Grabbable>() is { IsGrabbed: true } grab ? grab : null;

    // wire between a merged node and a prior one was made after the join, undoing would cut it
    private bool Tangled()
    {
        var came = new HashSet<ScriptGraphNode>();
        foreach (var move in _moves)
        {
            if (!move.Node.IsDestroyed)
                came.Add(move.Node);
        }
        foreach (var node in _into.Nodes)
        {
            bool over = came.Contains(node);
            foreach (var wire in node.Inputs)
            {
                if (Across(wire.Node.Target, over, came))
                    return true;
            }
            foreach (var wire in node.Exits)
            {
                if (Across(wire.Node.Target, over, came))
                    return true;
            }
            foreach (var value in node.Values)
            {
                if (value.Reference.Target is ScriptGraphNode named && Across(named, over, came))
                    return true;
            }
        }
        return false;
    }

    private static bool Across(ScriptGraphNode? other, bool over, HashSet<ScriptGraphNode> came)
        => other is { IsDestroyed: false } && came.Contains(other) != over;
}
