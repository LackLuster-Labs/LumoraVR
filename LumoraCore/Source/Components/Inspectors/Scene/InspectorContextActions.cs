// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class InspectorContextActions : ContextMenuOffer
{
    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        // dev tool only, shows while the dev tool is EQUIPPED not in the default menu
        // never in worlds that forbid editing, the sync layer enforces that gate too
        if (World?.AllowsWorldEditing != true)
            return;
        var devTool = OwnParts.Component<Interaction.DevToolItem>(Slot?.ActiveUserRoot?.Slot);
        if (devTool == null || !devTool.IsEquipped)
            return;

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Tool,
            Colour = RingColour.Inspector,
            IconPath = "inspect",
            Label = InspectorLocale.Title.Resolve(),
            Detail = InspectorLocale.TitleDetail.Resolve(),
            FillColor = new[] { 0.16f, 0.20f, 0.30f, 0.92f },
            OnPressed = _ => OpenInspector(),
        });
    }

    private void OpenInspector()
    {
        var world = World;
        var userRoot = Slot?.ActiveUserRoot;
        if (world != null)
            Open(world, userRoot != null ? OwnParts.Component<Interaction.DevToolItem>(userRoot.Slot) : null);
    }

    // the dev tool's selected slot, else the world. the menu item and the inspect key both open it here - xlinka
    internal static void Open(World world, Interaction.DevToolItem? devTool)
        => SceneInspectorPanel.Spawn(world, devTool?.SelectedSlot.Target ?? world.RootSlot);
}
