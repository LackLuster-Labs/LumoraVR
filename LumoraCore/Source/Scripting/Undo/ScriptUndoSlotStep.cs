// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

internal sealed class ScriptUndoSlotStep : ScriptUndoStep
{
    public const string LocalPenName = "Undo Parked";

    private readonly Slot _slot;
    private readonly bool _destroy;
    private Slot? _parent;
    private float3 _position;
    private floatQ _rotation;
    private float3 _scale;
    private bool _active;

    // undo pen the slot is parked in, while parked
    private Slot? _pen;

    private ScriptUndoSlotStep(Slot slot, bool destroy)
    {
        _slot = slot;
        _destroy = destroy;
    }

    // Record Spawn, the slots placement gets captured when the batch closes
    public static ScriptUndoSlotStep Spawned(Slot slot) => new(slot, destroy: false);

    public static ScriptUndoSlotStep Destroyed(ScriptContext ctx, Slot slot)
    {
        var step = new ScriptUndoSlotStep(slot, destroy: true);
        step.TakePlace();
        if (!step.Park(ctx))
            throw new UnauthorizedAccessException("the slot could not be put out of the world");
        return step;
    }

    public override bool Close()
    {
        if (_slot.IsDestroyed)
            return false;
        if (!_destroy)
            TakePlace();
        return true;
    }

    public override bool Undo(ScriptContext ctx) => _destroy ? Restore(ctx) : Park(ctx);

    public override bool Redo(ScriptContext ctx) => _destroy ? Park(ctx) : Restore(ctx);

    public override void Evict()
    {
        var pen = _pen;
        _pen = null;
        if (pen == null || _slot.IsDestroyed || !ReferenceEquals(_slot.Parent, pen))
            return;
        if (_slot.IsLocalElement)
        {
            _slot.Destroy();
            return;
        }
        // already removed from the world as the script's principal, this only finishes it -xlinka
        using (_slot.World?.DataModelPermissions?.EnterSystemBypass())
            _slot.Destroy();
    }

    public override bool Same(ScriptUndoStep other)
        => !_destroy && other is ScriptUndoSlotStep { _destroy: false } step && ReferenceEquals(step._slot, _slot);

    public override string Describe()
        => _destroy ? UndoLocale.Destroy.Resolve() : UndoLocale.SpawnNamed(_slot.Name.Value ?? string.Empty).Resolve();

    private void TakePlace()
    {
        _parent = _slot.Parent;
        _position = _slot.LocalPosition.Value;
        _rotation = _slot.LocalRotation.Value;
        _scale = _slot.LocalScale.Value;
        _active = _slot.ActiveSelf.Value;
    }

    private bool Park(ScriptContext ctx)
    {
        if (_slot.IsDestroyed)
            return false;
        var pen = Pen(ctx);
        if (pen == null)
            return false;
        if (!ReferenceEquals(_slot.Parent, pen))
        {
            ScriptWrites.Check(ctx, _slot.ParentSlotRef);
            ScriptWrites.Check(ctx, _slot.ActiveSelf);
            if (!_slot.TrySetParent(pen, preserveGlobalTransform: false) || !ReferenceEquals(_slot.Parent, pen))
                return false;
        }
        _slot.ActiveSelf.Value = false;
        _pen = pen;
        return true;
    }

    // back under its old parent at its old pose. if the parent got destroyed the step is refused, not left somewhere
    // it never was
    private bool Restore(ScriptContext ctx)
    {
        if (_slot.IsDestroyed)
            return false;
        var parent = _parent ?? ctx.World.RootSlot;
        if (parent == null || parent.IsDestroyed)
            return false;
        ScriptWrites.Check(ctx, _slot.ParentSlotRef);
        ScriptWrites.Check(ctx, _slot.LocalPosition);
        ScriptWrites.Check(ctx, _slot.LocalRotation);
        ScriptWrites.Check(ctx, _slot.LocalScale);
        ScriptWrites.Check(ctx, _slot.ActiveSelf);
        if (!ReferenceEquals(_slot.Parent, parent)
            && (!_slot.TrySetParent(parent, preserveGlobalTransform: false) || !ReferenceEquals(_slot.Parent, parent)))
            return false;
        _slot.LocalPosition.Value = _position;
        _slot.LocalRotation.Value = _rotation;
        _slot.LocalScale.Value = _scale;
        _slot.ActiveSelf.Value = _active;
        _pen = null;
        return true;
    }

    private static Slot? Pen(ScriptContext ctx)
    {
        var world = ctx.World;
        if (UndoGraveyard.Find(world) is { } found)
            return found;
        // the pen is the world's, whichever script requests it first
        using (world.DataModelPermissions?.EnterSystemBypass())
            return UndoGraveyard.Acquire(world);
    }
}
