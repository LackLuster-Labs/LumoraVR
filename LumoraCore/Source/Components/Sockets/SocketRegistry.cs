// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Logger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Sockets;

// every socket and plug in a world, the first one to late update each frame runs the whole pass so sockets and
// plugs always read the same frame - xlinka
public sealed class SocketRegistry
{
    private static readonly ConditionalWeakTable<World, SocketRegistry> Registries = new();

    private readonly World _world;
    private readonly List<Socket> _sockets = new();
    private readonly List<Plug> _plugs = new();
    private ulong _frame = ulong.MaxValue;
    private bool _running;

    private SocketRegistry(World world)
    {
        _world = world;
    }

    public static SocketRegistry? For(World? world)
        => world == null ? null : Registries.GetValue(world, static w => new SocketRegistry(w));

    public IReadOnlyList<Socket> Sockets => _sockets;
    public IReadOnlyList<Plug> Plugs => _plugs;

    internal void Add(Socket socket)
    {
        if (socket != null && !_sockets.Contains(socket))
            _sockets.Add(socket);
    }

    internal void Remove(Socket socket) => _sockets.Remove(socket);

    internal void Add(Plug plug)
    {
        if (plug != null && !_plugs.Contains(plug))
            _plugs.Add(plug);
    }

    internal void Remove(Plug plug) => _plugs.Remove(plug);

    internal void Tick()
    {
        if (_running || _world == null || _world.IsDisposed || _world.IsDestroyed)
            return;
        ulong frame = _world.Time?.UpdateIndex ?? 0;
        if (frame == _frame)
            return;
        _frame = frame;
        _running = true;
        try
        {
            using var bypass = _world.DataModelPermissions?.EnterSystemBypass();
            Run(_world.Time?.Delta ?? (1f / 60f));
        }
        catch (Exception ex)
        {
            Logger.Error($"SocketRegistry: socket pass threw - {ex}");
        }
        finally
        {
            _running = false;
        }
    }

    private void Run(float delta)
    {
        for (int i = _sockets.Count - 1; i >= 0; i--)
        {
            var socket = _sockets[i];
            if (socket == null || socket.IsDestroyed || socket.Slot == null || socket.Slot.IsDestroyed)
            {
                _sockets.RemoveAt(i);
                continue;
            }
            socket.Begin();
        }
        for (int i = _plugs.Count - 1; i >= 0; i--)
        {
            var plug = _plugs[i];
            if (plug == null || plug.IsDestroyed || plug.Slot == null || plug.Slot.IsDestroyed)
            {
                _plugs.RemoveAt(i);
                continue;
            }
            plug.Solve(_sockets);
        }
        foreach (var socket in _sockets)
            socket.Publish(delta);
        foreach (var plug in _plugs)
            plug.Publish(delta);
    }
}
