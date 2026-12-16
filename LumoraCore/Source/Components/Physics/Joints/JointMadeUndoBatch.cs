// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// a joint and whatever was added to let it work, bodies and colliders, as one step. they share one translator and come
// back in the order they were made, so a redone joint finds the redone body and not the one that is gone
internal sealed class JointMadeUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private sealed class Piece
    {
        public Slot Slot = null!;
        public Type Type = null!;
        public Component? Live;
        public DataTreeNode? Saved;
    }

    private readonly World _world;
    private readonly List<Piece> _pieces = new();
    private ReferenceTranslator _translator = new();

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private JointMadeUndoBatch(World world, in LocaleText step)
    {
        _world = world;
        LocalizedDescription = step;
    }

    public static JointMadeUndoBatch? Of(IReadOnlyList<Component> made, in LocaleText step)
    {
        if (made.Count == 0 || made[0].World is not { } world)
            return null;
        var batch = new JointMadeUndoBatch(world, step);
        foreach (var component in made)
        {
            if (component is { IsDestroyed: false, Slot: not null })
                batch._pieces.Add(new Piece { Slot = component.Slot, Type = component.GetType(), Live = component });
        }
        return batch;
    }

    public bool Undo()
    {
        _translator = new ReferenceTranslator();
        try
        {
            foreach (var piece in _pieces)
            {
                piece.Saved = null;
                if (piece.Live is not { IsDestroyed: false } live)
                    continue;
                var control = new SaveControl(piece.Slot, _translator) { SaveNonPersistent = true };
                control.ReserveWorkerIdentities(live);
                piece.Saved = live.Save(control);
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"JointMadeUndoBatch: couldn't keep a piece: {ex.Message}");
            return false;
        }
        bool any = false;
        for (int i = _pieces.Count - 1; i >= 0; i--)
        {
            if (_pieces[i].Live is { IsDestroyed: false } live)
            {
                live.Destroy();
                any = true;
            }
            _pieces[i].Live = null;
        }
        return any;
    }

    public bool Redo()
    {
        bool any = false;
        var loads = new List<LoadControl>();
        try
        {
            foreach (var piece in _pieces)
            {
                if (piece.Saved == null || piece.Slot.IsDestroyed)
                    continue;
                var component = piece.Slot.AttachComponent(piece.Type, runOnAttachBehavior: false);
                if (component == null)
                    continue;
                var control = new LoadControl(_world, _translator);
                component.Load(piece.Saved, control);
                loads.Add(control);
                piece.Live = component;
                any = true;
            }
            foreach (var control in loads)
                control.FinishLoad();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"JointMadeUndoBatch: couldn't bring a piece back: {ex.Message}");
            return false;
        }
        return any;
    }

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
    {
        if (element is not Slot slot)
            return false;
        foreach (var piece in _pieces)
        {
            if (UndoTargets.Touches(piece.Slot, slot))
                return true;
        }
        return false;
    }

    public void Retarget(UndoForward forward)
    {
        foreach (var piece in _pieces)
        {
            piece.Slot = forward.Live(piece.Slot)!;
            piece.Live = forward.Live(piece.Live);
        }
    }
}
