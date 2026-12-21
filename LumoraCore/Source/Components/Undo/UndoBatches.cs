// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// script undo parks slots here, and a big delete waits here while its snapshot is written. see SlotSnapshot.Pen - xlinka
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

// restore makes fresh IDs and needs the original parent, falling back to world root would bring deleted stuff back
// from the dead
public sealed class SlotExistenceUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private sealed class Entry
    {
        public Slot? Live;
        public Slot? Parent;
        public SlotSnapshot? Saved;
        // the id it had when taken out, the host can refuse the delete after it went here and give it back whole - xlinka
        public RefID Taken;
        // in the undo pen. Parked sits whole in the graveyard while Taking writes its snapshot, then Razing takes it
        // down. Loading is an undo coming back through the pen
        public Slot? Parked;
        public SlotSnapshot.Taking? Taking;
        public SlotSnapshot.Razing? Razing;
        public SlotSnapshot.Loading? Loading;
    }

    private readonly List<Entry> _entries = new();
    private readonly World _world;
    private readonly bool _isDestroy;
    private Slot? _assetsInto;
    private readonly ReferenceTranslator _translator = new();

    // steps with pen work still going in each world, so an undo or redo can finish those loads first
    private static readonly ConditionalWeakTable<World, List<SlotExistenceUndoBatch>> Working = new();
    private static readonly long SliceTicks = Stopwatch.Frequency * 4 / 1000;
    // a take down slice is half that, each destroy leaves about as much again for the frame end
    private static readonly long RazeSliceTicks = Stopwatch.Frequency * 2 / 1000;
    private readonly List<IUpdatable> _held = new();
    private Dictionary<RefID, RefID> _rebuilt = new();
    private Action? _work;
    private bool _queued;
    private bool _evicted;

    // set by the undo manager while it plays this step on its own. inside a composite the steps after this one need
    // its objects there when it returns, so only then may it use the pen
    internal bool Alone;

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

    // the hand and inspector deletes. a big object only moves into the undo pen in this frame, the rest follows over
    // the next ones
    public static SlotExistenceUndoBatch? DestroyThroughPen(World? world, IEnumerable<Slot> slots)
    {
        var batch = Create(world, DestroyOpenPanels(slots), UndoLocale.Destroy, isDestroy: true, assetsInto: null);
        if (batch == null)
            return null;
        return batch.TakeOut(pen: true) ? batch : null;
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

    public bool Undo() => _isDestroy ? PutBack() : TakeOut(pen: Alone);

    public bool Redo() => _isDestroy ? TakeOut(pen: Alone) : PutBack();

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
    private bool TakeOut(bool pen = false)
    {
        // an undo still loading comes in whole first, those are the parts this takes out
        FinishLoading();
        bool any = false, parked = false;
        foreach (var entry in _entries)
        {
            var slot = entry.Live;
            if (slot == null || slot.IsDestroyed || entry.Saved != null)
                continue;
            // open loom cards out first, the walks below and the destroy then never see them - xlinka
            Lumora.Core.Scripting.ScriptCardWork.LiftUnder(slot);
            if (UndoTargets.ContainsWornAvatar(slot) || !slot.MayDestroy())
                continue;
            var parent = slot.Parent;
            entry.Taken = slot.ReferenceID;
            if (pen && Park(slot))
            {
                entry.Parent = parent;
                entry.Parked = slot;
                entry.Taking = new SlotSnapshot.Taking(slot, _translator);
                entry.Live = null;
                any = parked = true;
                continue;
            }
            var into = _assetsInto is { IsDestroyed: false } holder ? holder : null;
            var saved = SlotSnapshot.TakeOut(slot, _translator, keepAssets: true, into);
            if (saved == null)
                continue;
            entry.Parent = parent;
            entry.Saved = saved;
            entry.Live = null;
            any = true;
        }
        if (parked)
            Queue();
        return any;
    }

    // one move into the graveyard. too small, refused, or something of it would stay behind or stay in use and the
    // frame does the lot as before
    private bool Park(Slot slot)
    {
        if (!SlotSnapshot.WorthPenning(slot) || !slot.ParentSlotRef.IsWriteAllowedQuietly())
            return false;
        var survivors = new List<Slot>();
        slot.CollectSurvivors(survivors);
        if (survivors.Count > 0 || slot.HasAssetsReferencedOutside())
            return false;
        try
        {
            if (UndoGraveyard.Acquire(_world) is not { } graveyard)
                return false;
            slot.SetParent(graveyard, preserveGlobalTransform: false);
            if (!ReferenceEquals(slot.Parent, graveyard))
                return false;
            Regroup(slot);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool PutBack()
    {
        // a take down under way ends first, its snapshot is what comes back
        foreach (var entry in _entries)
        {
            if (entry.Razing != null)
                FinishRazing(entry);
        }

        // all or nothing on the destination, a parent destroyed since means this step has nowhere valid to put its
        // slots back
        bool anySaved = false;
        foreach (var entry in _entries)
        {
            if (entry.Saved == null && entry.Parked == null)
                continue;
            anySaved = true;
            if (!UndoTargets.CanRestoreUnder(entry.Parent))
                return false;
        }
        if (!anySaved)
            return false;

        // still whole in the pen, it goes back with its own ids and nothing is rebuilt
        bool any = false;
        foreach (var entry in _entries)
        {
            if (entry.Parked is not { } parked)
                continue;
            entry.Parked = null;
            entry.Taking = null;
            MoveBack(parked, entry.Parent ?? _world.RootSlot);
            Regroup(parked);
            entry.Live = parked;
            any = true;
        }

        // the host kept it and gave it back with its own ids, so it is here already. a rebuild would be a second copy,
        // and its ids stay remembered so the rest of the step still points at it - xlinka
        foreach (var entry in _entries)
        {
            var taken = entry.Taken;
            if (entry.Saved == null || taken.IsNull || _world.ReferenceController?.GetObjectOrNull(in taken) is not Slot { IsDestroyed: false } kept)
                continue;
            entry.Saved = null;
            entry.Live = kept;
            any = true;
        }

        foreach (var entry in _entries)
            entry.Saved?.Forget();

        if (Alone && Stage())
            return true;

        var rebuilt = new Dictionary<RefID, RefID>();
        var back = new List<SlotSnapshot>();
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

    // the snapshots go with the step. what is still in the pen goes now since nothing can bring it back, a load under
    // way still lands since the step had already put it back
    public void OnEvicted()
    {
        _evicted = true;
        foreach (var entry in _entries)
        {
            if (entry.Parked != null)
            {
                entry.Taking = null;
                FinishRazing(entry);
            }
            if (entry.Loading == null)
                entry.Saved = null;
        }
        if (!HasLoading())
            Done();
    }

    // THE UNDO PEN
    // see SlotSnapshot.Pen. the world update plays a slice a frame till nothing is left in the pen

    // an undo or redo finishes the loads under way in its world first, the step it plays may point into one
    internal static void FinishLoads(World? world)
    {
        if (world == null || !Working.TryGetValue(world, out var working) || working.Count == 0)
            return;
        foreach (var batch in new List<SlotExistenceUndoBatch>(working))
            batch.FinishLoading();
    }

    // a big undo loads into the pen over the next frames and moves out whole, the step reads as done now
    private bool Stage()
    {
        int last = _entries.FindLastIndex(entry => entry.Saved != null);
        if (last < 0)
            return false;
        int counted = 0;
        bool worth = false;
        var gate = _world.DataModelPermissions;
        foreach (var entry in _entries)
        {
            if (entry.Saved is not { } saved)
                continue;
            // the move out of the pen would be refused where a load in place is not, under another user's body
            if (gate != null && !gate.AllowsPlacingUnder(null, entry.Parent ?? _world.RootSlot))
                return false;
            if (!worth)
                worth = saved.WorthStaging(counted, out counted);
        }
        if (!worth || Pen() == null)
            return false;
        for (int i = 0; i <= last; i++)
        {
            if (_entries[i].Saved is { } saved)
                _entries[i].Loading = new SlotSnapshot.Loading(saved, more: i < last);
        }
        _rebuilt = new Dictionary<RefID, RefID>();
        Queue();
        return true;
    }

    private Slot? Pen()
    {
        try
        {
            return UndoGraveyard.Acquire(_world);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Queue()
    {
        var working = Working.GetValue(_world, _ => new List<SlotExistenceUndoBatch>());
        if (!working.Contains(this))
            working.Add(this);
        if (_queued)
            return;
        _queued = true;
        _world.RunOnNextUpdate(_work ??= Work);
    }

    private void Done()
    {
        if (Working.TryGetValue(_world, out var working))
            working.Remove(this);
    }

    private bool HasLoading() => _entries.Exists(entry => entry.Loading != null);

    private void Work()
    {
        _queued = false;
        if (_world.IsDisposed || _world.IsDestroyed)
            return;
        if (Step(Stopwatch.GetTimestamp() + SliceTicks))
            Queue();
        else
            Done();
    }

    // true while anything is left
    private bool Step(long until)
    {
        bool pending = false;
        foreach (var entry in _entries)
        {
            if (entry.Parked is not { } parked)
                continue;
            if (parked.IsDestroyed)
            {
                // taken down by someone else first, nothing of it can come back
                entry.Parked = null;
                entry.Taking = null;
                entry.Razing = null;
                continue;
            }
            if (!UndoGraveyard.Holds(parked))
            {
                // moved back out by someone, it goes now as it would have without the pen
                FinishTaking(entry);
                continue;
            }
            if (entry.Taking is { } taking)
            {
                if (taking.Step(until))
                {
                    entry.Saved = taking.Snapshot;
                    entry.Taking = null;
                    entry.Razing = new SlotSnapshot.Razing(parked);
                }
                pending = true;
                continue;
            }
            if (entry.Razing is { } razing && !razing.Step(System.Math.Min(until, Stopwatch.GetTimestamp() + RazeSliceTicks)))
            {
                pending = true;
                continue;
            }
            entry.Razing = null;
            entry.Parked = null;
        }
        if (HasLoading() && StepLoads(until))
            pending = true;
        return pending;
    }

    // true while parts are still to load. startups and hooks are held like a staged spawn's and let go on landing
    private bool StepLoads(long until)
    {
        var pen = Pen();
        var updates = _world.UpdateManager;
        _world.BeginDeferredHookCreation();
        updates?.HoldStartups(_held);
        try
        {
            foreach (var entry in _entries)
            {
                if (entry.Loading is { Done: false } loading
                    && !loading.Step(pen ?? entry.Parent ?? _world.RootSlot, until, _rebuilt))
                    return true;
            }
        }
        finally
        {
            updates?.EndStartupHold();
            _world.EndDeferredHookCreation();
        }
        Land();
        return false;
    }

    // every part is in, the objects move out of the pen together and the rest of a put back follows as before
    private void Land()
    {
        var back = new List<SlotSnapshot>();
        foreach (var entry in _entries)
        {
            if (entry.Loading is not { } loading)
                continue;
            entry.Loading = null;
            if (loading.Slot is not { IsDestroyed: false } slot || entry.Saved is not { } saved)
                continue;
            MoveBack(slot, entry.Parent ?? _world.RootSlot);
            Regroup(slot);
            saved.Landed(_rebuilt);
            entry.Live = slot;
            entry.Saved = null;
            back.Add(saved);
        }
        UndoForward.Rebuilt(_world, _rebuilt);
        foreach (var saved in back)
            saved.DropKeptAssets();
        _world.UpdateManager?.ReleaseStartups(_held);
        _held.Clear();
        _rebuilt = new Dictionary<RefID, RefID>();
        if (_evicted)
        {
            foreach (var entry in _entries)
                entry.Saved = null;
        }
    }

    // as system on the authority, the way a survivor hangs back. on any other machine a plain move, and where that is
    // refused the move a load in place would have made anyway
    private void MoveBack(Slot slot, Slot parent)
    {
        bool authority = _world.IsAuthority;
        try
        {
            using (authority ? _world.DataModelPermissions?.EnterSystemBypass() : default)
                slot.SetParent(parent, preserveGlobalTransform: false);
        }
        catch (UnauthorizedAccessException)
        {
        }
        if (authority || ReferenceEquals(slot.Parent, parent))
            return;
        using (_world.DataModelPermissions?.EnterSystemBypass())
            slot.SetParent(parent, preserveGlobalTransform: false);
    }

    // loom nodes deep in an object that moved in or out of the pen, see ScriptNodeGroups.MovedUnder
    private void Regroup(Slot slot) => _world.ScriptsIfAny?.Groups.MovedUnder(slot);

    private void FinishLoading()
    {
        if (!HasLoading())
            return;
        while (StepLoads(0))
        {
        }
        if (!_entries.Exists(entry => entry.Parked != null))
            Done();
    }

    private static void FinishTaking(Entry entry)
    {
        if (entry.Taking is { } taking)
        {
            taking.Step(0);
            entry.Saved = taking.Snapshot;
            entry.Taking = null;
        }
        FinishRazing(entry);
    }

    private static void FinishRazing(Entry entry)
    {
        if (entry.Parked is { } parked)
            (entry.Razing ??= new SlotSnapshot.Razing(parked)).Step(0);
        entry.Razing = null;
        entry.Parked = null;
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

    // a locked size isnt undone, false drops the step and the undo goes on to the one before it - xlinka
    private bool Apply(float scale)
    {
        if (_userRoot == null || _userRoot.IsDestroyed || UserScaleContextActions.IsLocked(_userRoot))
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
