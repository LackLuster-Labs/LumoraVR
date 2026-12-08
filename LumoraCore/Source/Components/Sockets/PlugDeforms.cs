// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Meshes;

namespace Lumora.Core.Components.Sockets;

// which plug bends which renderer, the renderer hooks ask here while they pick materials. one plug per renderer,
// the shader only carries one path - xlinka
public static class PlugDeforms
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Component, Plug> ByRenderer = new(ReferenceEqualityComparer.Instance);

    public static Plug? For(Component renderer)
    {
        lock (Gate)
        {
            if (!ByRenderer.TryGetValue(renderer, out var plug))
                return null;
            if (plug.IsDestroyed)
            {
                ByRenderer.Remove(renderer);
                return null;
            }
            return plug;
        }
    }

    internal static void Claim(Plug plug)
    {
        var mine = new List<Component>();
        foreach (var renderer in plug.ActiveRenderers)
            if (renderer != null && !renderer.IsDestroyed && MeshSource.IsRenderer(renderer))
                mine.Add(renderer);
        lock (Gate)
        {
            Drop(plug);
            foreach (var renderer in mine)
                ByRenderer[renderer] = plug;
        }
        TellRenderers(plug);
    }

    internal static void Release(Plug plug)
    {
        lock (Gate)
            Drop(plug);
        TellRenderers(plug);
    }

    private static void Drop(Plug plug)
    {
        List<Component>? gone = null;
        foreach (var (renderer, owner) in ByRenderer)
            if (ReferenceEquals(owner, plug) || renderer.IsDestroyed)
                (gone ??= new List<Component>()).Add(renderer);
        if (gone != null)
            foreach (var renderer in gone)
                ByRenderer.Remove(renderer);
    }

    // its materials go through the hook again, a plug starting or stopping a bend swaps them
    public static void TellRenderers(Plug plug)
    {
        foreach (var renderer in plug.ActiveRenderers)
        {
            switch (renderer)
            {
                case MeshRenderer mesh when !mesh.IsDestroyed:
                    mesh.MaterialsChanged = true;
                    mesh.MarkChangeDirty();
                    break;
                case SkinnedMeshRenderer skinned when !skinned.IsDestroyed:
                    skinned.MaterialsChanged = true;
                    skinned.MarkChangeDirty();
                    break;
            }
        }
    }
}
