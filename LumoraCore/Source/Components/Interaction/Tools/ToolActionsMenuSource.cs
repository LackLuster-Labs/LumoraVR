// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Interaction;

// Lives on the tool item slot so it is collected only while held. Actions follow equip and undo items on the holding hand root ring.
[ComponentCategory("Interaction/Tools")]
public sealed class ToolActionsMenuSource : ContextMenuItemSource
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
        for (int i = first; i < page.Items.Count; i++)
            page.Items[i].Group = ContextMenuGroup.Tool;
    }
}
