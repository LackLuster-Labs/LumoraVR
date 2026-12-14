// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Persistence;

// keep unresolved saved IDs locally and write them back on save so unavailable targets can round-trip
// any reference write clears the retained ID - xlinka
internal interface IUnresolvedReference
{
    void KeepUnresolved(Guid id);
}

internal static class UnresolvedReferences
{
    private sealed class Kept
    {
        public Guid Id;
    }

    private static readonly ConditionalWeakTable<SyncElement, Kept> Table = new();

    public static void Keep(SyncElement reference, Guid id) => Table.AddOrUpdate(reference, new Kept { Id = id });

    public static bool TryGet(SyncElement reference, out Guid id)
    {
        if (Table.TryGetValue(reference, out var kept))
        {
            id = kept.Id;
            return true;
        }
        id = default;
        return false;
    }

    public static void Drop(SyncElement reference) => Table.Remove(reference);
}
