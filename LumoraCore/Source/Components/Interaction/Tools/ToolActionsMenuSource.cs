// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Interaction;

// sits on the tool item slot so its only collected while held
// the actions go after equip and undo on the holding hands root ring
[ComponentCategory("Interaction/Tools")]
public sealed class ToolActionsMenuSource : ContextMenuOffer
{
    public readonly SyncRef<EquippableTool> Tool;

    public ToolActionsMenuSource()
    {
        Tool = new SyncRef<EquippableTool>(this);
    }

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        var tool = Tool.Target;
        if (tool == null || tool.IsDestroyed || !tool.Enabled.Value)
            return;
        if (!tool.IsEquipped)
            return;
        if (context?.Side != null && tool.ActiveTool is HandTool hand && hand.Side.Value != context.Side)
            return;

        int first = page.Items.Count;
        tool.PopulateToolActions(page, context!);
        // entries for a held item keep the Held group
        for (int i = first; i < page.Items.Count; i++)
        {
            if (page.Items[i].Group != ContextMenuGroup.Held)
                page.Items[i].Group = ContextMenuGroup.Tool;
        }
    }
}
