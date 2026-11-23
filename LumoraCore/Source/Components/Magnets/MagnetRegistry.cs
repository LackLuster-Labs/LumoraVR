// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components.Magnets;

public sealed class MagnetRegistry
{
    private static readonly ConditionalWeakTable<World, MagnetRegistry> Registries = new();

    private readonly List<MagnetSocket> _sockets = new();
    private readonly List<MagnetGuide> _guides = new();

    private MagnetRegistry() { }

    // created on first use, null world gives null
    public static MagnetRegistry? For(World? world)
        => world == null ? null : Registries.GetValue(world, static _ => new MagnetRegistry());

    // prunes dead entries on read
    public IReadOnlyList<MagnetSocket> Sockets
    {
        get { Prune(_sockets); return _sockets; }
    }

    // prunes dead entries on read
    public IReadOnlyList<MagnetGuide> Guides
    {
        get { Prune(_guides); return _guides; }
    }

    public bool HasAutoAttachSockets
    {
        get
        {
            var sockets = Sockets;
            for (int i = 0; i < sockets.Count; i++)
            {
                if (sockets[i].AutoAttach.Value && sockets[i].Enabled.Value)
                    return true;
            }
            return false;
        }
    }

    internal void Register(MagnetSocket socket)
    {
        if (socket != null && !_sockets.Contains(socket))
            _sockets.Add(socket);
    }

    internal void Unregister(MagnetSocket socket)
    {
        if (socket != null)
            _sockets.Remove(socket);
    }

    internal void Register(MagnetGuide guide)
    {
        if (guide != null && !_guides.Contains(guide))
            _guides.Add(guide);
    }

    internal void Unregister(MagnetGuide guide)
    {
        if (guide != null)
            _guides.Remove(guide);
    }

    private static void Prune<T>(List<T> list) where T : Component
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var entry = list[i];
            if (entry == null || entry.IsDestroyed || entry.Slot == null || entry.Slot.IsDestroyed)
                list.RemoveAt(i);
        }
    }
}
