// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components;

internal sealed class ColliderUserRound
{
    public const int Interval = 5;

    private static readonly ConditionalWeakTable<World, ColliderUserRound> Rounds = new();

    private readonly World _world;
    private readonly List<ColliderOccupancy> _trackers = new();
    private int _turn;
    private bool _running;

    private ColliderUserRound(World world)
    {
        _world = world;
    }

    public static ColliderUserRound For(World world) => Rounds.GetValue(world, static w => new ColliderUserRound(w));

    public void Add(ColliderOccupancy tracker)
    {
        if (_trackers.Contains(tracker))
            return;
        _trackers.Add(tracker);
        if (_running)
            return;
        _running = true;
        _world.StartCoroutine(Run());
    }

    public void Remove(ColliderOccupancy tracker) => _trackers.Remove(tracker);

    private IEnumerator Run()
    {
        while (_trackers.Count > 0 && !_world.IsDisposed)
        {
            int turn = _turn;
            _turn = (_turn + 1) % Interval;
            var permissions = _world.DataModelPermissions;
            for (int i = turn; i < _trackers.Count; i += Interval)
            {
                try
                {
                    // the host keeps the who is inside list as the trackers own upkeep, a frozen world refused it as an
                    // edit and the round threw every frame
                    using (permissions != null ? permissions.EnterOwnUpkeep(_trackers[i]) : default)
                        _trackers[i].Look();
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"ColliderOccupancy: look failed on {_trackers[i].Slot?.Name.Value}: {ex.Message}");
                }
            }
            yield return null;
        }
        _running = false;
    }
}
