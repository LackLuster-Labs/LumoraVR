// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

public sealed class ScriptPortSnap : IDisposable
{
    private const float SearchRadius = 2.5f;

    private readonly Slot _end;
    private readonly Magnet _magnet;
    private readonly Slot _sockets;
    private readonly Dictionary<MagnetSocket, (ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port)> _ports = new();
    private readonly List<MagnetSocket> _scratch = new();

    // port snapped to by the last Pull, null for none
    public (ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port)? Snapped { get; private set; }

    public int SocketCount => _ports.Count;

    private ScriptPortSnap(Slot end, Magnet magnet, Slot sockets)
    {
        _end = end;
        _magnet = magnet;
        _sockets = sockets;
    }

    // null when nothing in reach fits the port the drag started from
    public static ScriptPortSnap? Begin(ScriptCardHandle from, float reach)
    {
        var world = from.World;
        if (world == null || from.Node is not { } source || source.Board is not { View: { } view }
            || !view.TryPortPoint(source, from.Kind, from.Port, out var origin))
            return null;
        var fitting = ScriptGraphEditing.FittingPorts(from);
        if (fitting.Count == 0)
            return null;

        var end = world.RootSlot.AddLocalSlot("Wire end");
        var magnet = end.AttachComponent<Magnet>();
        magnet.Radius.Value = 0f;
        magnet.UseGuides.Value = false;
        magnet.AllowAutoAttach.Value = false;
        var sockets = world.RootSlot.AddLocalSlot("Port sockets");
        var snap = new ScriptPortSnap(end, magnet, sockets);
        foreach (var port in fitting)
        {
            if (!TryPortPoint(port, out var point) || (point - origin).Length > SearchRadius)
                continue;
            var slot = sockets.AddLocalSlot(port.Port);
            slot.GlobalPosition = point;
            var socket = slot.AttachComponent<MagnetSocket>();
            socket.MaxDistance.Value = reach;
            socket.SettleTime.Value = 0f;
            socket.MagnetWhitelist.Add(magnet);
            magnet.SocketWhitelist.Add(socket);
            snap._ports[socket] = port;
        }
        return snap;
    }

    // nearest fitting port within reach of a loose world point, null for none
    public float3? Pull(float3 loose)
    {
        Snapped = null;
        if (_end.IsDestroyed)
            return null;
        foreach (var (socket, port) in _ports)
        {
            if (!socket.IsDestroyed && TryPortPoint(port, out var point))
                socket.Slot.GlobalPosition = point;
        }
        _end.GlobalPosition = loose;

        MagnetSocket? best = null;
        float nearest = float.MaxValue;
        if (MagnetHelper.CollectSockets(_magnet, loose, floatQ.Identity, _scratch) > 0)
        {
            foreach (var socket in _scratch)
            {
                float distance = socket.DistanceTo(loose);
                if (distance < nearest)
                {
                    nearest = distance;
                    best = socket;
                }
            }
        }
        if (best == null || !_ports.TryGetValue(best, out var found) || found.Node.IsDestroyed)
            return null;
        Snapped = found;
        return best.Slot.GlobalPosition;
    }

    // the fitting port the ray passes nearest within reach, whatever depth its card stands at. direction has to be a
    // unit vector
    public float3? PullAlong(float3 origin, float3 direction)
    {
        Snapped = null;
        if (_end.IsDestroyed)
            return null;
        (ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port)? best = null;
        float3 at = default;
        float nearest = float.MaxValue;
        foreach (var (socket, port) in _ports)
        {
            if (socket.IsDestroyed || !TryPortPoint(port, out var point))
                continue;
            socket.Slot.GlobalPosition = point;
            float along = float3.Dot(point - origin, direction);
            if (along <= 0f)
                continue;
            float apart = (origin + direction * along - point).Length;
            if (apart > socket.MaxDistance.Value || apart >= nearest)
                continue;
            nearest = apart;
            best = port;
            at = point;
        }
        if (best is not { } found || found.Node.IsDestroyed)
            return null;
        Snapped = found;
        return at;
    }

    public ScriptCardHandle? SnappedHandle()
        => Snapped is { } port && !port.Node.IsDestroyed ? port.Node.Board?.View?.CardOf(port.Node)?.FindHandle(port.Kind, port.Port) : null;

    public void Dispose()
    {
        Snapped = null;
        _ports.Clear();
        _scratch.Clear();
        if (!_sockets.IsDestroyed)
            _sockets.Destroy();
        if (!_end.IsDestroyed)
            _end.Destroy();
    }

    // port wire anchor as its own graph draws it
    private static bool TryPortPoint((ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port) port, out float3 point)
    {
        point = default;
        return !port.Node.IsDestroyed && port.Node.Board?.View is { } view && view.TryPortPoint(port.Node, port.Kind, port.Port, out point);
    }
}
