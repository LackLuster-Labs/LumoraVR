// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core;

public class SyncRefDictionary<TKey, TValue> : SyncObjectDictionary<TKey, SyncRef<TValue>>
    where TKey : notnull
    where TValue : class, IWorldElement
{
    // null when the key is missing or the ref is empty
    public new TValue? this[TKey key]
    {
        get => base[key]?.Target;
        set => Add(key).Target = value!;
    }

    // an existing key gets retargeted, never an error, base add-or-return
    public void Add(TKey key, TValue? target)
    {
        Add(key).Target = target!;
    }

    public bool TryGetTarget(TKey key, out TValue? target)
    {
        if (TryGetValue(key, out var reference))
        {
            target = reference.Target;
            return true;
        }
        target = null;
        return false;
    }

    // the SyncRef itself, for drives and drop targets
    public SyncRef<TValue>? GetReference(TKey key) => base[key];

    public IEnumerable<TValue?> Targets
    {
        get
        {
            foreach (var reference in Values)
                yield return reference.Target;
        }
    }

    public bool ContainsTarget(TValue? target)
    {
        foreach (var reference in Values)
        {
            if (ReferenceEquals(reference.Target, target))
                return true;
        }
        return false;
    }

    public override string ToString() => $"SyncRefDictionary<{typeof(TKey).Name}, {typeof(TValue).Name}>[{Count}]";
}
