// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// Script undo parks slots here; delete undo uses snapshots instead.
public static class UndoGraveyard
{
    private const string SlotName = "UndoGraveyard";

    public static Slot? Acquire(World? world)
    {
        var root = world?.RootSlot;
        if (root == null)
            return null;

        var graveyard = root.FindChild(SlotName, recursive: false);
        if (graveyard == null || graveyard.IsDestroyed)
        {
            // makers own allocation, in the worlds byte a frozen world refuses even the host and leaves a half-made pen -xlinka
            using var own = world!.EnterLocalUserAllocation();
            graveyard = root.AddSlot(SlotName);
            graveyard.Persistent.Value = false;
            graveyard.ActiveSelf.Value = false;
        }
        return graveyard;
    }

    public static Slot? Find(World? world)
    {
        var graveyard = world?.RootSlot?.FindChild(SlotName, recursive: false);
        return graveyard == null || graveyard.IsDestroyed ? null : graveyard;
    }

    public static bool IsGraveyard(Slot? slot)
        => slot != null && slot.Parent is { IsRootSlot: true } && slot.SlotName.Value == SlotName;

    // anything parked in here is out of the world, even though the slot still reads alive
    public static bool Holds(Slot? slot)
    {
        for (var current = slot; current != null; current = current.Parent)
        {
            if (IsGraveyard(current))
                return true;
        }
        return false;
    }

    // on manager teardown. the pen is shared so destroy it only once empty and only on the authority, or every peer
    // that saw the user leave sends its own destroy
    public static void DisposeIfEmpty(World? world)
    {
        if (world == null || !world.IsAuthority)
            return;
        var graveyard = Find(world);
        if (graveyard != null && graveyard.Children.Count == 0 && graveyard.Components.Count == 0)
            graveyard.Destroy();
    }
}

// Restore creates fresh IDs and requires the original parent. Falling back to world root would resurrect deleted content.
public sealed class SlotExistenceUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private sealed class Entry
    {
        public Slot? Live;
        public Slot? Parent;
        public SlotSnapshot? Saved;
    }

    private readonly List<Entry> _entries = new();
    private readonly World _world;
    private readonly bool _isDestroy;
    private Slot? _assetsInto;
    private readonly ReferenceTranslator _translator = new();

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private SlotExistenceUndoBatch(World world, LocaleText description, bool isDestroy, Slot? assetsInto)
    {
        _world = world;
        LocalizedDescription = description;
        _isDestroy = isDestroy;
        _assetsInto = assetsInto;
    }

    // the slots as they stand now, the rebuilt ones after an undo
    public IEnumerable<Slot> Slots
    {
        get
        {
            foreach (var entry in _entries)
            {
                if (entry.Live is { IsDestroyed: false } live)
                    yield return live;
            }
        }
    }

    // skips slots the actor may not destroy, the plain destroy refuses those too. null when nothing was deleted
    public static SlotExistenceUndoBatch? Destroy(World? world, IEnumerable<Slot> slots)
        => Destroy(world, slots, UndoLocale.Destroy);

    public static SlotExistenceUndoBatch? Destroy(World? world, IEnumerable<Slot> slots, LocaleText description)
    {
        var batch = Create(world, DestroyOpenPanels(slots), description, isDestroy: true, assetsInto: null);
        if (batch == null)
            return null;
        return batch.TakeOut() ? batch : null;
    }

    // assets still in use outside the object stay, under assetsInto or a new holder at the world root
    internal static SlotExistenceUndoBatch? DestroyKeepingAssets(Slot slot, Slot? assetsInto, LocaleText description)
    {
        var batch = Create(slot.World, new[] { slot }, description, isDestroy: true, assetsInto);
        if (batch == null)
            return null;
        return batch.TakeOut() ? batch : null;
    }

    // an open panel goes for real like its close button does, rebuilt it would come back as a panel nothing opened -xlinka
    private static List<Slot> DestroyOpenPanels(IEnumerable<Slot> slots)
    {
        var rest = new List<Slot>();
        foreach (var slot in slots)
        {
            if (slot == null || slot.IsDestroyed)
                continue;
            if (!slot.IsInOpenPanel)
                rest.Add(slot);
            else if (slot.MayDestroy())
                slot.Destroy();
        }
        return rest;
    }

    // freshly created slots, for undoable duplicate/spawn. loom cards a copy brought along off the object go with it
    public static SlotExistenceUndoBatch? Created(World? world, IEnumerable<Slot> slots, LocaleText description)
        => Create(world, WithMadeAlong(slots), description, isDestroy: false, assetsInto: null);

    private static IEnumerable<Slot> WithMadeAlong(IEnumerable<Slot> slots)
    {
        foreach (var slot in slots)
        {
            yield return slot;
            if (slot == null)
                continue;
            foreach (var along in Lumora.Core.Scripting.ScriptGraphCopies.MadeWith(slot))
                yield return along;
        }
    }

    private static SlotExistenceUndoBatch? Create(World? world, IEnumerable<Slot> slots, LocaleText description, bool isDestroy,
        Slot? assetsInto)
    {
        if (world == null)
            return null;

        var batch = new SlotExistenceUndoBatch(world, description, isDestroy, assetsInto);
        var taken = new HashSet<Slot>();
        foreach (var slot in slots)
        {
            if (slot == null || slot.IsDestroyed || !taken.Add(slot))
                continue;
            // the root can't be destroyed, and a refused root step would replay as nothing while reporting success
            if (slot.IsRootSlot)
                continue;
            if (isDestroy && !slot.MayDestroy())
                continue;
            batch._entries.Add(new Entry { Live = slot, Parent = slot.Parent });
        }
        // one inside another goes with it, taken out separately the inner snapshot would bring back a second copy
        batch._entries.RemoveAll(entry => InsideAnother(entry.Live!, taken));
        return batch._entries.Count > 0 ? batch : null;
    }

    private static bool InsideAnother(Slot slot, HashSet<Slot> taken)
    {
        for (var at = slot.Parent; at != null; at = at.Parent)
        {
            if (taken.Contains(at))
                return true;
        }
        return false;
    }

    public bool Undo() => _isDestroy ? PutBack() : TakeOut();

    public bool Redo() => _isDestroy ? TakeOut() : PutBack();

    public bool ReferencesElement(IWorldElement element)
    {
        if (element is not Slot slot)
            return false;
        foreach (var entry in _entries)
        {
            if (UndoTargets.Touches(entry.Live, slot) || UndoTargets.Touches(entry.Parent, slot))
                return true;
        }
        return false;
    }

    public void Retarget(UndoForward forward)
    {
        _assetsInto = forward.Live(_assetsInto);
        foreach (var entry in _entries)
        {
            entry.Live = forward.Live(entry.Live);
            entry.Parent = forward.Live(entry.Parent);
        }
    }

    // a worn avatar stays, wearing changes what the object means and an old step cant take the body away
    private bool TakeOut()
    {
        bool any = false;
        foreach (var entry in _entries)
        {
            var slot = entry.Live;
            if (slot == null || slot.IsDestroyed || entry.Saved != null || UndoTargets.ContainsWornAvatar(slot) || !slot.MayDestroy())
                continue;
            var parent = slot.Parent;
            var into = _assetsInto is { IsDestroyed: false } holder ? holder : null;
            var saved = SlotSnapshot.TakeOut(slot, _translator, keepAssets: true, into);
            if (saved == null)
                continue;
            entry.Parent = parent;
            entry.Saved = saved;
            entry.Live = null;
            any = true;
        }
        return any;
    }

    private bool PutBack()
    {
        // all or nothing on the destination, a parent destroyed since means this step has nowhere valid to put its
        // slots back
        bool anySaved = false;
        foreach (var entry in _entries)
        {
            if (entry.Saved == null)
                continue;
            anySaved = true;
            if (!UndoTargets.CanRestoreUnder(entry.Parent))
                return false;
        }
        if (!anySaved)
            return false;

        foreach (var entry in _entries)
            entry.Saved?.Forget();

        var rebuilt = new Dictionary<RefID, RefID>();
        var back = new List<SlotSnapshot>();
        bool any = false;
        // the snapshots share one translator, the first load finishing would write off a wire into a later one as
        // never resolved. a copy and the loom card it brought along off the object wire both ways ffs
        int last = _entries.FindLastIndex(entry => entry.Saved != null);
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var saved = entry.Saved;
            if (saved == null)
                continue;
            var slot = saved.PutBack(entry.Parent ?? _world.RootSlot, rebuilt, more: i < last);
            if (slot == null)
                continue;
            entry.Live = slot;
            entry.Saved = null;
            back.Add(saved);
            any = true;
        }
        UndoForward.Rebuilt(_world, rebuilt);
        foreach (var saved in back)
            saved.DropKeptAssets();
        return any;
    }

    // the snapshots go with the step, their objects are already destroyed
    public void OnEvicted()
    {
        foreach (var entry in _entries)
            entry.Saved = null;
    }
}

public sealed class UserScaleUndoBatch : IUndoBatch
{
    private readonly UserRoot _userRoot;
    private readonly float _before;
    private readonly float _after;

    public LocaleText LocalizedDescription => UndoLocale.Scale;

    public string Description => LocalizedDescription.Resolve();

    public UserScaleUndoBatch(UserRoot userRoot, float before, float after)
    {
        _userRoot = userRoot;
        _before = before;
        _after = after;
    }

    public bool Undo() => Apply(_before);

    public bool Redo() => Apply(_after);

    private bool Apply(float scale)
    {
        if (_userRoot == null || _userRoot.IsDestroyed)
            return false;
        var feet = _userRoot.FeetPosition;
        _userRoot.GlobalScale = scale;
        _userRoot.ShiftBy(feet - _userRoot.FeetPosition);
        return true;
    }

    public void OnEvicted()
    {
    }
}

internal static class UndoTargets
{
    // wearing changes what a world object means, old spawn/move steps can't take the body away -xlinka
    public static bool ContainsWornAvatar(Slot slot)
    {
        foreach (var form in slot.GetComponentsInChildren<Avatar.AvatarForm>())
        {
            if (form.Wearer != null)
                return true;
        }
        return false;
    }

    // null parent = the slot was at the world top, still restorable
    public static bool CanRestoreUnder(Slot? parent) => parent == null || !parent.IsDestroyed;

    public static bool Touches(Slot? candidate, Slot subtreeRoot)
    {
        if (candidate == null)
            return false;
        return ReferenceEquals(candidate, subtreeRoot) || candidate.IsDescendantOf(subtreeRoot);
    }
}
