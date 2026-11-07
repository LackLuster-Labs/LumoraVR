// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using LiteNetLib;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Transport.LNL;

public class LNLManager
{
    public const int DEFAULT_PORT = 7777;
    public const string APP_ID = "LumoraVR-LNL2";

    private List<LNLListener> _listeners = new();
    private List<LNLConnection> _connections = new();

    // a closed connection left in the list keeps its sessions handlers and through them the whole bloody joined world
    // alive for the rest of the run
    // replaced whole so a join on another thread cant change what the poll walks -xlinka
    private readonly object _gate = new();
    private LNLConnection[] _polled = Array.Empty<LNLConnection>();

    public LNLConnection CreateConnection(Uri uri, bool dontRoute = false, IPAddress bindIP = null!)
    {
        bindIP ??= IPAddress.Any;

        var connection = new LNLConnection(APP_ID, uri, dontRoute, bindIP);
        lock (_gate)
        {
            _connections.Add(connection);
            _polled = _connections.ToArray();
        }

        LumoraLogger.Debug($"[lnl] Created LNL connection to {uri}");
        return connection;
    }

    public List<LNLListener> CreateListeners(ushort port)
    {
        var listeners = new List<LNLListener>();

        var globalListener = new LNLListener(APP_ID, port, IPAddress.Any);
        if (globalListener.IsInitialized)
        {
            _listeners.Add(globalListener);
            listeners.Add(globalListener);
            LumoraLogger.Debug($"[lnl] Created LNL listener on 0.0.0.0:{port}");
        }

        return listeners;
    }

    // platform driver calls this every frame
    public void PollEvents()
    {
        foreach (var listener in _listeners)
        {
            listener.Poll();
        }

        bool anyClosed = false;
        foreach (var connection in System.Threading.Volatile.Read(ref _polled))
        {
            connection.Poll();
            anyClosed |= connection.IsClosed;
        }
        if (anyClosed)
        {
            lock (_gate)
            {
                _connections.RemoveAll(static c => c.IsClosed);
                _polled = _connections.ToArray();
            }
        }
    }

    public void TransmitData(byte[] data, int length, List<IConnection> targets, bool reliable, bool background)
    {
        foreach (var target in targets)
        {
            target.Send(data, length, reliable, background);
        }
    }

    public void Stop()
    {
        LNLConnection[] connections;
        lock (_gate)
        {
            connections = _connections.ToArray();
            _connections.Clear();
            _polled = Array.Empty<LNLConnection>();
        }
        foreach (var connection in connections)
        {
            connection.Close();
        }

        foreach (var listener in _listeners)
        {
            listener.Stop();
        }
        _listeners.Clear();

        LumoraLogger.Log("[lnl] LNL Manager shut down");
    }
}
