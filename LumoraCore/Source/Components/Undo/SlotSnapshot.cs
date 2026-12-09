// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// undo allocates fresh IDs and forwards references because guests cannot recreate another owners allocation - xlinka
internal sealed partial class SlotSnapshot
{
    // IDs follow CollectIdentities order, worker first, so the rebuilt traversal can pair identities.
    private readonly struct Piece
    {
        public readonly Guid Id;
        public readonly RefID[] Ids;

        public Piece(Guid id, RefID[] ids)
        {
            Id = id;
            Ids = ids;
        }
    }

    // children a destroy let out to world root, with their original parents
    private readonly struct Survivor
    {
        public readonly Slot Slot;
        public readonly RefID Parent;
        public readonly float3 Position;
        public readonly floatQ Rotation;
        public readonly float3 Scale;

        public Survivor(Slot slot)
        {
            Slot = slot;
            Parent = slot.Parent?.ReferenceID ?? RefID.Null;
            Position = slot.LocalPosition.Value;
            Rotation = slot.LocalRotation.Value;
            Scale = slot.LocalScale.Value;
        }
    }

    private const int DeferHooksFromPieces = 256;

    private readonly World _world;
    private readonly ReferenceTranslator _translator;
    private readonly List<Piece> _pieces = new();
    private readonly List<Survivor> _survivors = new();
    private readonly List<Slot> _kept = new();
    private DataTreeNode? _saved;
    // the versions the save stamped, without them the load reads every type as a version 0 file and migrates it. an
    // undone delete came back with wrap modes on Slot and capsules two radii taller - xlinka
    private DataTreeDictionary? _versions;
    private Slot? _holder;
    private bool _madeHolder;

    public string Name { get; }

    private SlotSnapshot(World world, ReferenceTranslator translator, DataTreeNode saved, string name)
    {
        _world = world;
        _translator = translator;
        _saved = saved;
        Name = name;
    }

    // assetsInto null = assets still used outside stay in the holder the slot is or sits in, else move to a new one at
    // the world root, same as Destroy Preserving Assets. null back = nothing changed
    public static SlotSnapshot? TakeOut(Slot slot, ReferenceTranslator translator, bool keepAssets, Slot? assetsInto)
    {
        var world = slot.World;
        if (world == null || slot.IsDestroyed || slot.IsRootSlot)
            return null;

        var survivors = new List<Slot>();
        slot.CollectSurvivors(survivors);
        var control = new SaveControl(slot, translator) { KeepAll = true };
        control.LeaveOut(new HashSet<Slot>(survivors), new HashSet<Component>());
        DataTreeNode saved;
        var versions = new DataTreeDictionary();
        try
        {
            control.ReserveSubtreeIdentities(slot);
            saved = slot.SaveDetached(control);
            control.StoreTypeVersions(versions);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Undo: '{slot.Name.Value}' could not be saved and was left in place: {ex.Message}");
            return null;
        }

        var snapshot = new SlotSnapshot(world, translator, saved, slot.Name.Value ?? string.Empty) { _versions = versions };
        snapshot.CollectPieces(slot, control);
        foreach (var survivor in survivors)
            snapshot._survivors.Add(new Survivor(survivor));

        // out first like the destroy would, the preserving strip below walks the whole tree, bodies included
        foreach (var survivor in survivors)
            Slot.LetOut(survivor);

        bool keep = keepAssets && slot.HasAssetsReferencedOutside();
        var hierarchy = keep ? new HashSet<Slot>() : null;
        if (keep)
            slot.GenerateHierarchy(hierarchy!);
        Slot? into = null;
        bool made = false;
        try
        {
            if (keep)
                into = slot.DestroyKeepingAssets(assetsInto, out made);
            else
                slot.Destroy();
        }
        catch (UnauthorizedAccessException ex)
        {
            // the keeping strip removes components one by one and can get refused halfway, so finish with the plain
            // destroy which takes what this actor may not remove quietly instead of leaving half a fucking object -xlinka
            if (!slot.IsDestroyed && keep && TryPlainDestroy(slot))
                Logging.Logger.Log($"Undo: '{slot.Name.Value}' could not keep its assets and was deleted whole: {ex.Message}");
            else if (!slot.IsDestroyed)
            {
                snapshot.HangBackSurvivors(new Dictionary<RefID, RefID>());
                Logging.Logger.Log($"Undo: '{slot.Name.Value}' was not deleted: {ex.Message}");
                return null;
            }
        }

        if (hierarchy != null)
        {
            foreach (var part in hierarchy)
            {
                if (!part.IsDestroyed)
                    snapshot._kept.Add(part);
            }
            // a holder deleted while still in use keeps its own parts, only one made for this delete goes once empty
            snapshot._holder = into;
            snapshot._madeHolder = made;
        }
        return snapshot;
    }

    private static bool TryPlainDestroy(Slot slot)
    {
        try
        {
            slot.Destroy();
            return slot.IsDestroyed;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void CollectPieces(Slot slot, SaveControl control)
    {
        AddPiece(slot);
        foreach (var component in slot.Components)
        {
            if (component != null && control.Writes(component) && !control.LeavesOut(component))
                AddPiece(component);
        }
        foreach (var child in slot.Children)
        {
            if (child != null && control.Writes(child) && !control.LeavesOut(child))
                CollectPieces(child, control);
        }
    }

    private void AddPiece(Worker worker)
    {
        if (!_translator.TryGetGlobal(worker.ReferenceID, out var id))
            return;
        var ids = new List<RefID>();
        UndoSerialization.CollectIdentities(worker, ids);
        _pieces.Add(new Piece(id, ids.ToArray()));
    }

    // every snapshot of a step lets go of its old ids before any is rebuilt, so a reference from one into another waits
    // for the rebuilt element instead of landing on a dead id
    public void Forget()
    {
        foreach (var piece in _pieces)
        {
            foreach (var id in piece.Ids)
                _translator.Forget(id);
        }
    }

    // old ids go into rebuilt paired with the new ones, null when the parent is gone or the load failed
    // more = other snapshots of the step still to come, a reference into one of those has to keep waiting for it
    public Slot? PutBack(Slot parent, Dictionary<RefID, RefID> rebuilt, bool more = false)
    {
        var saved = _saved;
        if (saved == null || parent == null || parent.IsDestroyed)
            return null;

        bool deferHooks = _pieces.Count >= DeferHooksFromPieces;
        if (deferHooks)
            _world.BeginDeferredHookCreation();
        var control = new LoadControl(_world, _translator);
        if (_versions != null)
            control.LoadTypeVersions(_versions);
        Slot? slot = null;
        try
        {
            slot = parent.AddSlot(string.Empty);
            slot.Load(saved, control);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Undo: rebuilding '{Name}' failed: {ex.Message}");
        }
        finally
        {
            control.FinishLoad(keepWaiting: more);
            if (deferHooks)
                _world.EndDeferredHookCreation();
        }
        if (slot == null || slot.IsDestroyed)
            return null;

        Pair(rebuilt);
        HangBackSurvivors(rebuilt);
        _saved = null;
        _pieces.Clear();
        _survivors.Clear();
        return slot;
    }

    private void Pair(Dictionary<RefID, RefID> rebuilt)
    {
        var controller = _world.ReferenceController;
        var now = new List<RefID>();
        int partial = 0;
        foreach (var piece in _pieces)
        {
            if (!_translator.TryGetLocal(piece.Id, out var id) || controller?.GetObjectOrNull(in id) is not Worker worker)
                continue;
            now.Clear();
            UndoSerialization.CollectIdentities(worker, now);
            if (now.Count == piece.Ids.Length)
            {
                for (int i = 0; i < now.Count; i++)
                {
                    if (!piece.Ids[i].IsNull && !now[i].IsNull)
                        rebuilt[piece.Ids[i]] = now[i];
                }
            }
            else
            {
                rebuilt[piece.Ids[0]] = id;
                partial++;
            }
        }
        if (partial > 0)
            Logging.Logger.Log($"Undo: {partial} rebuilt part(s) of '{Name}' came back with a different shape; only the parts themselves are re-aimed");
    }

    private void HangBackSurvivors(Dictionary<RefID, RefID> rebuilt)
    {
        var controller = _world.ReferenceController;
        var root = _world.RootSlot;
        foreach (var survivor in _survivors)
        {
            var slot = survivor.Slot;
            if (slot == null || slot.IsDestroyed || !ReferenceEquals(slot.Parent, root)
                || (slot.ActiveUserRoot is { } body && ReferenceEquals(body.Slot, slot)))
                continue;
            var parentId = rebuilt.TryGetValue(survivor.Parent, out var moved) ? moved : survivor.Parent;
            if (controller?.GetObjectOrNull(in parentId) is not Slot { IsDestroyed: false } parent)
                continue;
            Slot.HangBack(slot, parent, survivor.Position, survivor.Rotation, survivor.Scale);
        }
    }

    // after the references were aimed, kept assets go once nothing outside draws with them any more and the holder
    // made for them goes once empty
    public void DropKeptAssets()
    {
        foreach (var part in _kept)
        {
            if (part.IsDestroyed || part.HasAssetsReferencedOutside() || !part.MayDestroy())
                continue;
            try
            {
                part.Destroy();
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        _kept.Clear();
        var holder = _holder;
        _holder = null;
        if (_madeHolder && holder is { IsDestroyed: false } && holder.Children.Count == 0 && holder.Components.Count == 0
            && holder.MayDestroy())
        {
            try
            {
                holder.Destroy();
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
