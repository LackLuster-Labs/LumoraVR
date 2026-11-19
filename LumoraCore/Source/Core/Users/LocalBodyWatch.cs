// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;

namespace Lumora.Core;

internal sealed class LocalBodyWatch
{
    private const int MissingFrames = 10;
    private const double AskAgainSeconds = 10.0;

    private UserRoot? _lastRoot;
    private int _missing;
    private bool _asked;
    private double _askedAt;

    public static bool IsWhole(User user, UserRoot? root)
        => root != null && !root.IsDestroyed && root.Slot is { IsDestroyed: false }
           && ReferenceEquals(root.TargetUser.Target, user);

    public void Update(World world, User user)
    {
        var root = user.Root;
        if (IsWhole(user, root))
        {
            bool replaced = _lastRoot != null && !ReferenceEquals(_lastRoot, root);
            // the missing-root watchdog can create the first body before a late spawner arrives.
            // run join equipment setup for that body too; each part checks whether it already exists - xlinka
            if (!ReferenceEquals(_lastRoot, root))
                SpawnerOf(world)?.RebuildOwnedEquipment(user);
            _lastRoot = root;
            if (replaced)
                LocalRespawn.Tell(world, user, newBody: true);
            _missing = 0;
            _asked = false;
            return;
        }

        if (_lastRoot == null)
            return;
        if (_asked && world.TotalTime - _askedAt < AskAgainSeconds)
            return;
        if (++_missing < MissingFrames)
            return;
        Ask(world, user);
    }

    // Respawn action, fresh body even when this one looks whole, for whatever else broke
    public void AskNow(World world, User user) => Ask(world, user);

    // logs once a spell, the re-ask and the watchdog keep asking for as long as the body stays gone
    private void Ask(World world, User user)
    {
        if (!_asked)
            Logging.Logger.Log($"[Respawn] '{user.UserName.Value}' has no working body in '{world.WorldName.Value}', asking for a new one");
        _missing = 0;
        _asked = true;
        _askedAt = world.TotalTime;
        if (user.RespawnRequest.Value)
            user.RespawnRequest.Value = false;
        user.RespawnRequest.Value = true;
    }

    private static SimpleUserSpawn? SpawnerOf(World world)
        => world.RootSlot?.GetComponentInChildren<SimpleUserSpawn>();
}
