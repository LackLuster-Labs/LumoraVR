// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class InspectorContextActions : ContextMenuItemSource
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
            Label = InspectorLocale.Title.Resolve(),
            FillColor = new[] { 0.16f, 0.20f, 0.30f, 0.92f },
            OnPressed = _ => OpenInspector(),
        });
    }

    private void OpenInspector()
    {
        var world = World;
        if (world == null)
            return;

        // prefer the equipped dev tool's selected slot
        Slot? target = null;
        var userRoot = Slot?.ActiveUserRoot;
        if (userRoot != null)
        {
            var devTool = OwnParts.Component<Interaction.DevToolItem>(userRoot.Slot);
            target = devTool?.SelectedSlot.Target;
        }
        target ??= world.RootSlot;

        SceneInspectorPanel.Spawn(world, target);
    }
}
