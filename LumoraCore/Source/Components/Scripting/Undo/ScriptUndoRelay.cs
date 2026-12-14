// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// Host retains undo records. Only host offers and owner requests are accepted; owner identity comes from the relay RefID.
[ComponentCategory("Hidden")]
public sealed class ScriptUndoRelay : Component
{
    private const string RelaySlotName = "ScriptUndoRelay";

    [NonPersistent]
    public readonly SyncList<ScriptUndoOffer> Offers = new();
    [NonPersistent]
    public readonly SyncList<ScriptUndoRequest> Requests = new();

    // owners machine only. history batches by number, last request per batch, taken numbers. request gets rewritten
    // when the entry differs so a foreign write the host ignores never replaces the owners
    private readonly Dictionary<int, ScriptUndoProxy> _held = new();
    private readonly Dictionary<int, (bool Undone, bool LetGo)> _asked = new();
    private readonly List<ScriptUndoProxy> _gone = new();
    private readonly List<int> _again = new();
    private readonly HashSet<int> _taken = new();
    private bool _closing;

    public override void OnAwake()
    {
        base.OnAwake();
        Offers.MarkHostOnly();
    }

    public override void OnStart()
    {
        base.OnStart();
        if (World?.IsAuthority == true)
            World.Scripts.Undo.Register(this);
    }

    public override void OnDestroy()
    {
        World?.ScriptsIfAny?.Undo.Unregister(this);
        // host releases its offers on its own once the relay is gone
        _closing = true;
        if (_held.Count > 0 && ScriptUndoHub.LocalHistory(World) is { } history)
        {
            var held = new List<ScriptUndoProxy>(_held.Values);
            _held.Clear();
            foreach (var proxy in held)
                history.ClearUndoPoints(batch => ReferenceEquals(batch, proxy));
        }
        base.OnDestroy();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (IsOwnersMachine)
            Take();
    }

    private bool IsOwnersMachine
        => World is { IsAuthority: false, LocalUser: { } local } && local.AllocationID.Value == ReferenceID.GetUserByte();

    // pulls new offers into the local user's history, drops what the host released, clears finished requests
    private void Take()
    {
        var history = ScriptUndoHub.LocalHistory(World);
        for (int i = 0; i < Offers.Count; i++)
        {
            var offer = Offers[i];
            int id = offer.Id.Value;
            if (!_taken.Add(id))
                continue;
            if (offer.Dropped.Value || history == null)
            {
                Write(id, undone: false, letGo: true);
                continue;
            }
            var proxy = new ScriptUndoProxy(this, id, offer.Description.Value ?? string.Empty);
            _held[id] = proxy;
            Write(id, undone: false, letGo: false);
            history.Record(proxy);
        }

        _gone.Clear();
        foreach (var (id, proxy) in _held)
        {
            if (FindOffer(id) is not { Dropped.Value: false })
                _gone.Add(proxy);
        }
        foreach (var proxy in _gone)
        {
            if (history == null || history.ClearUndoPoints(batch => ReferenceEquals(batch, proxy)) == 0)
                LetGo(proxy.Id);
        }

        for (int i = Requests.Count - 1; i >= 0; i--)
        {
            var request = Requests[i];
            int id = request.Id.Value;
            if (!_taken.Contains(id) || _held.ContainsKey(id) || FindOffer(id) != null || !IsMine(request))
                continue;
            _asked.Remove(id);
            _taken.Remove(id);
            using (World.DataModelPermissions?.EnterActor(World.LocalUser))
                Requests.RemoveAt(i);
        }

        _again.Clear();
        foreach (var (id, asked) in _asked)
        {
            if (FindOffer(id) == null)
                continue;
            if (FindRequest(id) is not { } request || request.Undone.Value != asked.Undone || request.LetGo.Value != asked.LetGo)
                _again.Add(id);
        }
        foreach (int id in _again)
            Write(id, _asked[id].Undone, _asked[id].LetGo);
    }

    // undo or redo one batch from the owner's history. false when the host released it, the history drops it then
    internal bool Ask(int id, bool undone)
    {
        if (IsDestroyed || !IsOwnersMachine || FindOffer(id) is not { Dropped.Value: false })
            return false;
        Write(id, undone, letGo: false);
        return true;
    }

    internal void LetGo(int id)
    {
        _held.Remove(id);
        if (_closing || IsDestroyed || !IsOwnersMachine)
            return;
        Write(id, FindRequest(id)?.Undone.Value ?? false, letGo: true);
    }

    private void Write(int id, bool undone, bool letGo)
    {
        _asked[id] = (undone, letGo);
        using (World.DataModelPermissions?.EnterActor(World.LocalUser))
        {
            var request = FindRequest(id);
            if (request == null)
            {
                request = Requests.Add();
                request.Id.Value = id;
            }
            if (request.Undone.Value != undone)
                request.Undone.Value = undone;
            if (request.LetGo.Value != letGo)
                request.LetGo.Value = letGo;
        }
    }

    internal ScriptUndoOffer? FindOffer(int id)
    {
        foreach (var offer in Offers)
        {
            if (offer.Id.Value == id)
                return offer;
        }
        return null;
    }

    private ScriptUndoRequest? FindRequest(int id)
    {
        foreach (var request in Requests)
        {
            if (request.Id.Value == id && IsMine(request))
                return request;
        }
        return null;
    }

    private bool IsMine(ScriptUndoRequest request) => request.ReferenceID.GetUserByte() == ReferenceID.GetUserByte();

    internal static ScriptUndoRelay? For(World world)
    {
        var local = world.LocalUser;
        var root = local?.Root?.Slot;
        if (local == null || root == null || root.IsDestroyed)
            return null;
        var existing = root.FindChild(RelaySlotName, false)?.GetComponent<ScriptUndoRelay>();
        if (existing != null && !existing.IsDestroyed && existing.ReferenceID.GetUserByte() == local.AllocationID.Value)
            return existing;
        if (!world.IsLocalAllocationReady)
            return null;
        var slot = world.AddLocalUserSlot(root, RelaySlotName);
        slot.Persistent.Value = false;
        using (world.EnterLocalUserAllocation())
            return slot.AttachComponent<ScriptUndoRelay>();
    }
}
