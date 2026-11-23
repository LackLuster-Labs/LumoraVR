// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public class UIGrabSpawner : GrabSpawnerBase, IProxySource, ICustomInspectorUI
{
    // copy faces like the panel, not the template
    public readonly Sync<bool> FaceLikePanel;

    public UIGrabSpawner()
    {
        FaceLikePanel = new Sync<bool>(this, true);
    }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (grabber == null)
            return null;

        // pull point is where the pointer hit the panel, so the copy appears under the cursor and the grab keeps it
        // there, no snap to the hand
        floatQ rotation = FaceLikePanel.Value && Slot != null && !Slot.IsDestroyed
            ? Slot.GlobalRotation
            : Template.Target?.GlobalRotation ?? floatQ.Identity;

        return Spawn(in spawnPoint, in rotation, overridePose: true);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.Template, Template.Target?.SlotName.Value is { } template ? template : GrabLocale.None);
        int max = MaxInstances.Value;
        InspectorStats.AddRow(ui, GrabLocale.LiveCopies, max > 0 ? $"{LiveInstances} / {max}" : LiveInstances.ToString());
        InspectorStats.AddRow(ui, GrabLocale.State, DescribeBlock() ?? GrabLocale.Ready);
    }
}
