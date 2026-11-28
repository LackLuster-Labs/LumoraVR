// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

public static class ElementInspector
{
    // the slot an element lives on, plus the component when it is one or sits inside one
    public static (Slot? Slot, Component? Component) OwnerOf(IWorldElement? element)
    {
        while (element != null)
        {
            if (element is Slot slot)
                return (slot, null);
            if (element is Component component)
                return (component.Slot, component);
            element = (element as SyncElement)?.Parent;
        }
        return (null, null);
    }

    public static bool CanOpen(IWorldElement? target)
    {
        var (slot, _) = OwnerOf(target);
        return target != null && !target.IsDestroyed && slot is { IsDestroyed: false };
    }

    // near is where it was opened from, an open panel close by gets a tab instead -xlinka
    public static bool Open(World? world, IWorldElement? target, float3 near)
    {
        if (world == null || target == null || target.IsDestroyed)
            return false;

        var (slot, component) = OwnerOf(target);
        if (component is MaterialProvider material && !material.IsDestroyed)
        {
            MaterialInspectorPanel.Spawn(world, material);
            return true;
        }

        if (slot == null || slot.IsDestroyed)
            return false;

        // the component opens once the panel stands, a moment later for a favourite inspectors first fetch. false
        // then too even though the panel is on its way
        var panel = SceneInspectorPanel.OpenOrFocus(world, slot, near, mineOnly: true, opened: shown =>
        {
            if (component is { IsDestroyed: false } && !SceneInspectorPanel.IsExpanded(shown.ExpandedComponents, component.ReferenceID.RawValue))
                shown.ExpandedComponents.Add(component.ReferenceID.RawValue);
        });
        return panel != null;
    }
}
