// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

// retain account or machine keys for rejoin and reload relinking
// only the authority maintains rows and upkeep bypasses edit freeze - xlinka
internal static class PerUserRows
{
    public static string? KeyOf(User? user)
        => user == null ? null : RefIDAllocator.HolderKey(user.AccountId.Value, user.MachineID.Value);

    // a row someone pointed at a person by hand or with a drive gets their key. only empty ones, this runs a lot and
    // SetOverride and a leave write the key themselves
    public static void NoteKeys<TRow>(SyncList<TRow> rows, World world) where TRow : class, ISyncMember, IUserRow, new()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null || !string.IsNullOrEmpty(row.UserKey.Value) || row.User.Target is not { IsDestroyed: false } user
                || KeyOf(user) is not { } key)
                continue;
            using (world.DataModelPermissions?.EnterSystemBypass())
                row.UserKey.Value = key;
        }
    }

    // by the time a leave lands the user reads as gone, the raw target still knows who it was
    public static void KeepKey<TRow>(SyncList<TRow> rows, World world, User leaver) where TRow : class, ISyncMember, IUserRow, new()
    {
        if (KeyOf(leaver) is not { } key)
            return;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null || !ReferenceEquals(row.User.RawTarget, leaver) || row.UserKey.Value == key)
                continue;
            using (world.DataModelPermissions?.EnterSystemBypass())
                row.UserKey.Value = key;
        }
    }

    // retain the first matching row and remove stale duplicates but leave keyless imported rows for their drives - xlinka
    public static void Relink<TRow>(SyncList<TRow> rows, World world, User user) where TRow : class, ISyncMember, IUserRow, new()
    {
        if (user.IsDestroyed || KeyOf(user) is not { } key)
            return;
        bool has = false;
        bool waiting = false;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null)
                continue;
            if (ReferenceEquals(row.User.Target, user))
                has = true;
            else if (Waits(row, key))
                waiting = true;
        }
        if (!waiting)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            for (int i = 0; i < rows.Count && !has; i++)
            {
                var row = rows[i];
                if (row != null && Waits(row, key))
                {
                    row.User.Target = user;
                    has = ReferenceEquals(row.User.Target, user);
                }
            }
            for (int i = rows.Count - 1; i >= 0 && has; i--)
            {
                if (rows[i] is { } row && Waits(row, key))
                    rows.RemoveAt(i);
            }
        }
    }

    public static void RelinkAll<TRow>(SyncList<TRow> rows, World world) where TRow : class, ISyncMember, IUserRow, new()
    {
        foreach (var user in world.GetAllUsers())
            Relink(rows, world, user);
    }

    // after relinking remove absent users when clear is set otherwise remove only unresolvable keyless rows - xlinka
    public static void Sweep<TRow>(SyncList<TRow> rows, World world, bool clear) where TRow : class, ISyncMember, IUserRow, new()
    {
        // no host user yet, its own row would read as someone gone
        if (world.LocalUser == null)
            return;
        IDisposable? bypass = null;
        bool entered = false;
        try
        {
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (rows[i] is not { } row || !Gone(row) || (!clear && !string.IsNullOrEmpty(row.UserKey.Value)))
                    continue;
                if (!entered)
                {
                    bypass = world.DataModelPermissions?.EnterSystemBypass();
                    entered = true;
                }
                rows.RemoveAt(i);
            }
        }
        finally
        {
            bypass?.Dispose();
        }
    }

    private static bool Waits(IUserRow row, string key)
        => row.User.Target == null && !row.User.IsDriven && row.UserKey.Value == key;

    // named someone, a key, a user or a saved user that never loaded, and no one live holds it. a row that never named
    // anyone is an imports positional placeholder or one just added by hand, never gone
    private static bool Gone(IUserRow row)
    {
        var user = row.User;
        if (user.Target != null || user.IsDriven)
            return false;
        return !string.IsNullOrEmpty(row.UserKey.Value) || !user.Value.IsNull || UnresolvedReferences.TryGet(user, out _);
    }
}
