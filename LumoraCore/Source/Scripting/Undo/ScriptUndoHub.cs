// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Scripting;

// offer host-closed batches to the owner's relay; only that owner may request undo or redo, restored under graph authority
// process newest undo and oldest redo first
// release on history removal, owner departure, capacity or unrestorable state, and notify the owner - xlinka
public sealed class ScriptUndoHub
{
    public const int MaxHeldPerPerson = 64;

    // seconds a batch waits for the owner's machine to have a relay before it's dropped
    public const double RelayWaitSeconds = 30.0;

    private sealed class Held
    {
        public int Id;
        public ScriptUndoBatch Batch = null!;
        public double At;
        public ScriptUndoRelay? OfferedOn;
        public bool Dropped;
    }

    private readonly World _world;
    private readonly Dictionary<User, List<Held>> _held = new();
    private readonly List<ScriptUndoRelay> _relays = new();
    private readonly List<User> _owners = new();
    private readonly HashSet<RefID> _ignored = new();
    private readonly Dictionary<int, ScriptUndoRequest> _requests = new();
    private int _nextId;
    private ScriptUndoRelay? _mine;

    // batches the host holds, and request counts
    public int HeldCount
    {
        get
        {
            int count = 0;
            foreach (var list in _held.Values)
                count += list.Count;
            return count;
        }
    }

    public int Undone { get; private set; }
    public int Redone { get; private set; }
    public int Refused { get; private set; }

    public int Ignored => _ignored.Count;
    public const int MaxIgnoredCounted = 1024;

    // relay requests read per frame. an owner needs one per held batch, past this the owner is flooding its own relay
    // so only its own undo goes unread
    public const int MaxRequestsRead = 4 * MaxHeldPerPerson;

    internal ScriptUndoHub(World world)
    {
        _world = world;
    }

    public static UndoManager? LocalHistory(World? world) => OwnParts.Component<UndoManager>(world?.LocalUser?.Root?.Slot);

    internal void Register(ScriptUndoRelay relay)
    {
        if (!_relays.Contains(relay))
            _relays.Add(relay);
    }

    internal void Unregister(ScriptUndoRelay relay) => _relays.Remove(relay);

    internal void Offer(User owner, ScriptUndoBatch batch)
    {
        if (!_held.TryGetValue(owner, out var list))
        {
            list = new List<Held>();
            _held[owner] = list;
        }
        int live = 0;
        foreach (var held in list)
        {
            if (!held.Dropped)
                live++;
        }
        for (int i = 0; i < list.Count && live >= MaxHeldPerPerson; i++)
        {
            if (list[i].Dropped)
                continue;
            Drop(list[i]);
            live--;
        }
        // dropped batches wait for the owner's machine to release them, bounded in case it never does
        for (int i = 0; i < list.Count && list.Count >= 2 * MaxHeldPerPerson; )
        {
            if (list[i].Dropped)
                Let(list, i);
            else
                i++;
        }
        list.Add(new Held { Id = ++_nextId, Batch = batch, At = _world.Time.TotalTime });
    }

    internal void Update(double now)
    {
        if (!_world.IsAuthority)
        {
            // only created in a world with scripts, joining one without makes nothing
            if (_mine is not { IsDestroyed: false } && _world.ScriptsIfAny?.Groups.NodeCount > 0)
                _mine = ScriptUndoRelay.For(_world);
            return;
        }
        if (_held.Count == 0)
            return;
        _owners.Clear();
        _owners.AddRange(_held.Keys);
        foreach (var owner in _owners)
        {
            var list = _held[owner];
            if (owner.IsDestroyed || !ReferenceEquals(owner.World, _world))
            {
                foreach (var held in list)
                {
                    if (!held.Dropped)
                        held.Batch.Evict();
                }
                _held.Remove(owner);
                continue;
            }
            Settle(owner, list, RelayOf(owner), now);
            if (list.Count == 0)
                _held.Remove(owner);
        }
    }

    private void Settle(User owner, List<Held> list, ScriptUndoRelay? relay, double now)
    {
        // drop when offered on a relay thats gone and took its history with it, dropped before being offered, or
        // waited too long for a relay
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var held = list[i];
            if (held.OfferedOn != null ? !ReferenceEquals(held.OfferedOn, relay)
                : held.Dropped || (relay == null && now - held.At > RelayWaitSeconds))
                Let(list, i);
        }
        if (relay == null)
            return;
        foreach (var held in list)
        {
            if (held.OfferedOn == null)
                Offer(relay, held);
        }

        ReadRequests(relay, owner);
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var held = list[i];
            if (!held.Dropped && held.OfferedOn != null && _requests.TryGetValue(held.Id, out var request) && request.Undone.Value
                && !held.Batch.IsUndone)
                Apply(held, undo: true);
        }
        for (int i = 0; i < list.Count; i++)
        {
            var held = list[i];
            if (!held.Dropped && held.OfferedOn != null && _requests.TryGetValue(held.Id, out var request) && !request.Undone.Value
                && held.Batch.IsUndone)
                Apply(held, undo: false);
        }
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var held = list[i];
            if (held.OfferedOn != null && _requests.TryGetValue(held.Id, out var request) && request.LetGo.Value)
                Let(list, i);
        }
    }

    private void Apply(Held held, bool undo)
    {
        if (held.Batch.Apply(undo))
        {
            if (undo)
                Undone++;
            else
                Redone++;
            return;
        }
        Refused++;
        Drop(held);
    }

    private void Drop(Held held)
    {
        held.Dropped = true;
        held.Batch.Evict();
        if (held.OfferedOn is { IsDestroyed: false } relay && relay.FindOffer(held.Id) is { } offer)
        {
            using (_world.DataModelPermissions?.EnterSystemBypass())
                offer.Dropped.Value = true;
        }
    }

    // removes the batch and its offer for good
    private void Let(List<Held> list, int index)
    {
        var held = list[index];
        list.RemoveAt(index);
        if (!held.Dropped)
            held.Batch.Evict();
        if (held.OfferedOn is { IsDestroyed: false } relay && relay.FindOffer(held.Id) is { } offer)
        {
            using (_world.DataModelPermissions?.EnterSystemBypass())
                relay.Offers.Remove(offer);
        }
    }

    // host bookkeeping on the owner's component, needs the system scope
    private void Offer(ScriptUndoRelay relay, Held held)
    {
        using (_world.DataModelPermissions?.EnterSystemBypass())
        {
            var offer = relay.Offers.Add();
            offer.Id.Value = held.Id;
            offer.Description.Value = held.Batch.Description;
        }
        held.OfferedOn = relay;
    }

    // relay in the owner's byte, minted by the owner's machine, not by the host
    private ScriptUndoRelay? RelayOf(User owner)
    {
        byte owned = owner.AllocationID.Value;
        var controller = _world.ReferenceController;
        for (int i = _relays.Count - 1; i >= 0; i--)
        {
            var relay = _relays[i];
            if (relay.IsDestroyed)
            {
                _relays.RemoveAt(i);
                continue;
            }
            if (relay.ReferenceID.GetUserByte() == owned && controller?.BelowScriptFence(relay.ReferenceID) != false)
                return relay;
        }
        return null;
    }

    private void ReadRequests(ScriptUndoRelay relay, User owner)
    {
        _requests.Clear();
        byte owned = owner.AllocationID.Value;
        var requests = relay.Requests;
        for (int i = 0; i < requests.Count && i < MaxRequestsRead; i++)
        {
            var request = requests[i];
            if (request.ReferenceID.GetUserByte() == owned && WrittenBy(request.Id, owner) && WrittenBy(request.Undone, owner)
                && WrittenBy(request.LetGo, owner))
                _requests.TryAdd(request.Id.Value, request);
            else if (_ignored.Count < MaxIgnoredCounted)
                _ignored.Add(request.ReferenceID);
        }
    }

    // null writer = value came with the element from the machine that made it
    private static bool WrittenBy(ConflictingSyncElement member, User owner)
        => member.LastModifyingUser is not { } writer || ReferenceEquals(writer, owner);
}
