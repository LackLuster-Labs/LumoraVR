// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Each move creates a replacement component; undo retains the current instance and retargets references on the return move.
public sealed class ComponentMoveUndo : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private Component? _live;
    private Slot _from;
    private Slot _to;

    public ComponentMoveUndo(Component moved, Slot from, Slot to)
    {
        _live = moved;
        _from = from;
        _to = to;
        LocalizedDescription = UndoText.WithArgs(SyncMemberEditorBuilder.NiceTypeName(moved.GetType()));
    }

    private static readonly LocaleText UndoText = "Undo.MoveComponent".AsLocale("Move {0}");

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    public bool Undo() => MoveTo(_from);

    public bool Redo() => MoveTo(_to);

    private bool MoveTo(Slot slot)
    {
        if (_live is not { IsDestroyed: false } live || !ComponentTransfer.CanTransfer(live, slot))
            return false;
        _live = ComponentTransfer.Move(live, slot);
        return _live != null;
    }

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && (UndoTargets.Touches(_from, slot) || UndoTargets.Touches(_to, slot));

    public void Retarget(UndoForward forward)
    {
        _from = forward.Live(_from)!;
        _to = forward.Live(_to)!;
        _live = forward.Live(_live);
    }
}
