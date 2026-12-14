// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Locked worlds skip inspector work, including saved and guest panels. Eligible open panels are removed by their creating peer or host; other attached components stay inert.
internal static class InspectorLock
{
    private static readonly LocaleText ToolName = "Inspector.Locked.Name".AsLocale("The inspector");

    // per world so a world torn down mid close takes its pending slots with it
    private static readonly ConditionalWeakTable<World, HashSet<Slot>> Closing = new();

    // world thread. true = the world is locked, skip the pass
    public static bool Holds(Component panel)
    {
        var world = panel.World;
        if (world == null || world.IsDestroyed || world.AllowsWorldEditing)
            return false;
        // only an open panel goes. the component on anything else, a saved bench or a body, sits there doing nothing,
        // binning the slot would take whatever else lives on it with it
        var slot = panel.Slot;
        if (slot is not { IsDestroyed: false, IsInOpenPanel: true } || slot.IsLocalElement || !(slot.IsMintedHere || slot.HostSetsUp))
            return true;
        var closing = Closing.GetOrCreateValue(world);
        if (!closing.Add(slot))
            return true;
        bool told = slot.IsMintedHere;
        world.RunSynchronously(() =>
        {
            closing.Remove(slot);
            if (slot.IsDestroyed || !slot.MayDestroy())
                return;
            slot.Destroy();
            if (told)
                ToolNotice.Refused(world, ToolName.Resolve());
        });
        return true;
    }
}
