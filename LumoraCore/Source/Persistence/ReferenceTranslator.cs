// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Persistence;

public sealed class ReferenceTranslator
{
    private readonly Dictionary<Guid, RefID> _globalToLocal = new();
    private readonly Dictionary<RefID, Guid> _localToGlobal = new();
    private Dictionary<Guid, List<ISyncRef>> _pendingRequests = new();
    private readonly bool _numbered;

    public ReferenceTranslator()
    {
    }

    private ReferenceTranslator(bool numbered) => _numbered = numbered;

    // ids from the RefIDs not fresh GUIDs so two saves of an unchanged world are byte-identical
    // change detection only, a file needs fresh ids
    public static ReferenceTranslator Numbered() => new(numbered: true);

    public bool HasLocal(RefID local) => _localToGlobal.ContainsKey(local);
    public bool HasGlobal(Guid global) => _globalToLocal.ContainsKey(global);

    public bool TryGetGlobal(RefID local, out Guid global) => _localToGlobal.TryGetValue(local, out global);
    public bool TryGetLocal(Guid global, out RefID local) => _globalToLocal.TryGetValue(global, out local);

    public Guid Fetch(RefID local)
    {
        if (local == RefID.Null)
            throw new InvalidOperationException("A null reference has nothing to look up");
        if (_localToGlobal.TryGetValue(local, out var existing))
            return existing;
        var global = _numbered ? FromRefID(local) : Guid.NewGuid();
        Associate(local, global);
        return global;
    }

    private static Guid FromRefID(RefID local)
    {
        Span<byte> bytes = stackalloc byte[16];
        BitConverter.TryWriteBytes(bytes, local.RawValue);
        return new Guid(bytes);
    }

    public void Associate(RefID local, Guid global)
    {
        if (local == RefID.Null)
            throw new InvalidOperationException("A null reference cannot be paired");
        _globalToLocal[global] = local;
        _localToGlobal[local] = global;

        if (_pendingRequests.TryGetValue(global, out var waiters))
        {
            foreach (var waiter in waiters)
                waiter.Value = local;
            _pendingRequests.Remove(global);
        }
    }

    public void Forget(RefID local)
    {
        if (!_localToGlobal.TryGetValue(local, out var global))
            return;
        _localToGlobal.Remove(local);
        if (_globalToLocal.TryGetValue(global, out var current) && current == local)
            _globalToLocal.Remove(global);
    }

    public void Request(Guid global, ISyncRef requestee)
    {
        if (_globalToLocal.TryGetValue(global, out var local))
        {
            requestee.Value = local;
            return;
        }
        if (!_pendingRequests.TryGetValue(global, out var list))
        {
            list = new List<ISyncRef>();
            _pendingRequests[global] = list;
        }
        list.Add(requestee);
    }

    // unresolved = targets that never loaded
    public Dictionary<Guid, List<ISyncRef>> TakeUnresolved()
    {
        var unresolved = _pendingRequests;
        _pendingRequests = new Dictionary<Guid, List<ISyncRef>>();
        return unresolved;
    }
}
