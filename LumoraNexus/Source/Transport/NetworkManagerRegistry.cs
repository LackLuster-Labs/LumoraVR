// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Transport;

// Register once at startup; URI lookup uses descending Priority, independent of registration order. - xlinka
public static class NetworkManagerRegistry
{
    private static readonly object _lock = new();
    private static readonly List<INetworkManager> _managers = new();

    public static IReadOnlyList<INetworkManager> Managers
    {
        get
        {
            lock (_lock)
            {
                return _managers.ToArray();
            }
        }
    }

    public static void Register(INetworkManager manager)
    {
        if (manager == null) throw new ArgumentNullException(nameof(manager));
        lock (_lock)
        {
            if (_managers.Contains(manager)) return;
            // dedup by type not instance, registration makes a fresh manager every bloody call so a second call adds
            // a duplicate transport with a second listener on the same scheme -xlinka
            foreach (var existing in _managers)
            {
                if (existing.GetType() == manager.GetType())
                {
                    LumoraLogger.Warn($"[lnl] NetworkManagerRegistry: {manager.GetType().Name} already registered - ignoring duplicate");
                    return;
                }
            }
            _managers.Add(manager);
            _managers.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        }
        LumoraLogger.Debug($"[lnl] NetworkManagerRegistry: registered {manager.GetType().Name} (priority {manager.Priority})");
    }

    public static void Unregister(INetworkManager manager)
    {
        if (manager == null) return;
        lock (_lock)
        {
            _managers.Remove(manager);
        }
    }

    public static void Clear()
    {
        lock (_lock)
        {
            _managers.Clear();
        }
    }

    // highest priority manager for the URI scheme, null if none handles it
    public static INetworkManager FindForUri(Uri uri)
    {
        if (uri == null) return null!;
        return FindForScheme(uri.Scheme);
    }

    public static INetworkManager FindForScheme(string scheme)
    {
        if (string.IsNullOrEmpty(scheme)) return null!;
        lock (_lock)
        {
            foreach (var manager in _managers)
            {
                if (manager.SupportsScheme(scheme)) return manager;
            }
        }
        return null!;
    }

    // for session listing filters and discovery validation
    public static List<string> AllSupportedSchemes()
    {
        var result = new List<string>();
        lock (_lock)
        {
            foreach (var manager in _managers)
            {
                manager.GetSupportedSchemes(result);
            }
        }
        return result;
    }

    // call once per frame from the engine loop
    public static void UpdateAll()
    {
        INetworkManager[] snapshot;
        lock (_lock)
        {
            snapshot = _managers.ToArray();
        }
        for (int i = 0; i < snapshot.Length; i++)
        {
            try
            {
                snapshot[i].Update();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"[lnl] NetworkManagerRegistry: {snapshot[i].GetType().Name}.Update threw: {ex}");
            }
        }
    }

    public static void StopAll()
    {
        INetworkManager[] snapshot;
        lock (_lock)
        {
            snapshot = _managers.ToArray();
            _managers.Clear();
        }
        foreach (var manager in snapshot)
        {
            try
            {
                manager.Stop();
                manager.Dispose();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"[lnl] NetworkManagerRegistry: {manager.GetType().Name}.Stop threw: {ex}");
            }
        }
    }
}
