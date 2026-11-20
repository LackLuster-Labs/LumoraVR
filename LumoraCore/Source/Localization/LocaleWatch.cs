// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Localization;

public interface ILocaleListener
{
    // on the listener's own world thread
    void LocaleChanged();
}

// dispatch locale changes on each listeners world thread - xlinka
public static class LocaleWatch
{
    private static readonly object _lock = new();
    private static readonly Dictionary<World, HashSet<ILocaleListener>> _byWorld = new();
    private static readonly Action<World> _onWorldGone = WorldGone;
    private static bool _hooked;

    public static void Add(World? world, ILocaleListener listener)
    {
        if (world == null || world.IsDestroyed || listener == null)
            return;
        lock (_lock)
        {
            if (!_hooked)
            {
                _hooked = true;
                LocaleManager.Changed += Changed;
            }
            if (!_byWorld.TryGetValue(world, out var set))
            {
                set = new HashSet<ILocaleListener>();
                _byWorld[world] = set;
                world.WhenDestroyed += _onWorldGone;
            }
            set.Add(listener);
        }
    }

    public static void Remove(World? world, ILocaleListener listener)
    {
        if (world == null || listener == null)
            return;
        lock (_lock)
        {
            if (_byWorld.TryGetValue(world, out var set))
                set.Remove(listener);
        }
    }

    private static void Changed()
    {
        List<World> worlds;
        lock (_lock)
            worlds = new List<World>(_byWorld.Keys);
        foreach (var world in worlds)
        {
            if (world.IsDestroyed || world.IsDisposed)
                continue;
            world.RunSynchronously(() => Tell(world));
        }
    }

    private static void Tell(World world)
    {
        ILocaleListener[] listeners;
        lock (_lock)
        {
            if (!_byWorld.TryGetValue(world, out var set) || set.Count == 0)
                return;
            listeners = new ILocaleListener[set.Count];
            set.CopyTo(listeners);
        }
        for (int i = 0; i < listeners.Length; i++)
        {
            try
            {
                listeners[i].LocaleChanged();
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"LocaleWatch: a listener failed on a language switch: {ex.Message}");
            }
        }
    }

    private static void WorldGone(World world)
    {
        lock (_lock)
            _byWorld.Remove(world);
    }
}
