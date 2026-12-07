// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Components;

// away styling is renderer-local and must never modify saved or synced avatar state - xlinka
internal sealed class AwayLook
{
    // while away a part equipped or loaded later picks the look up within this
    private const double RescanSeconds = 1.0;

    private HashSet<ImplementableComponent> _shown = new(ReferenceEqualityComparer.Instance);
    private HashSet<ImplementableComponent> _found = new(ReferenceEqualityComparer.Instance);
    private readonly List<AvatarSocket> _sockets = new();
    private readonly List<Slot> _parts = new();
    private readonly List<ImplementableComponent> _walked = new();
    private bool _away;
    private int _epoch;
    private double _scannedAt;

    public static bool Shows(UserRoot root)
        => !root.IsLocalUserRoot && root.World is { IsUserspace: false }
           && root.ActiveUser is { IsDestroyed: false } user && !user.IsPresent.Value;

    public void Tick(UserRoot root)
    {
        if (!Shows(root))
        {
            if (_away)
                Clear();
            return;
        }

        double now = root.World.Time.TotalTime;
        int epoch = Slot.StructureEpoch;
        if (_away && (epoch == _epoch || now - _scannedAt < RescanSeconds))
            return;
        _away = true;
        _epoch = epoch;
        _scannedAt = now;
        Scan(root);
    }

    public void Clear()
    {
        foreach (var renderer in _shown)
            Set(renderer, false);
        _shown.Clear();
        _away = false;
    }

    // scan equipped subtrees only so nameplates, tools and held items retain their appearance - xlinka
    private void Scan(UserRoot root)
    {
        _sockets.Clear();
        _parts.Clear();
        root.GetRegisteredComponents(_sockets, s => !s.IsDestroyed && s.HasEquipped);
        foreach (var socket in _sockets)
        {
            if (socket.Equipped.Target is Component { IsDestroyed: false, Slot: { IsDestroyed: false } part })
                _parts.Add(part);
        }
        _sockets.Clear();

        _found.Clear();
        for (int i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            if (Inside(part, i))
                continue;
            _walked.Clear();
            part.GetComponentsInChildren(_walked, true);
            foreach (var component in _walked)
            {
                if (component is MeshRenderer or SkinnedMeshRenderer)
                    _found.Add(component);
            }
        }
        _walked.Clear();
        _parts.Clear();

        // dropped since the last look, a swapped or unequipped part goes back to its own materials
        foreach (var renderer in _shown)
        {
            if (!_found.Contains(renderer))
                Set(renderer, false);
        }
        foreach (var renderer in _found)
            Set(renderer, true);
        (_shown, _found) = (_found, _shown);
        _found.Clear();
    }

    // a part under another part is already walked with it, the root form holds most of the head and hand pieces
    private bool Inside(Slot part, int index)
    {
        for (int i = 0; i < _parts.Count; i++)
        {
            if (i == index)
                continue;
            var other = _parts[i];
            if (part.IsDescendantOf(other) || (ReferenceEquals(part, other) && i < index))
                return true;
        }
        return false;
    }

    private static void Set(ImplementableComponent renderer, bool away)
    {
        if (renderer.IsDestroyed)
            return;
        switch (renderer)
        {
            case MeshRenderer mesh:
                mesh.SetLocalAway(away);
                break;
            case SkinnedMeshRenderer skin:
                skin.SetLocalAway(away);
                break;
        }
    }
}
