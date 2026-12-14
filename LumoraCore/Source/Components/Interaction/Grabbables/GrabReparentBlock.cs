// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.Interaction;

// not a lock, tools and the inspector can still set the parent directly and the permission gate decides edits -xlinka
[ComponentCategory("Interaction/Grabbables")]
public class GrabReparentBlock : Component, IReparentBlock, ICustomInspectorUI
{
    public readonly Sync<bool> Block;

    // 0 is this slot only.
    public readonly Sync<int> MaxDepth;

    public GrabReparentBlock()
    {
        Block = new Sync<bool>(this, true);
        MaxDepth = new Sync<int>(this, int.MaxValue);
    }

    public bool AllowsReparent(Slot target, Slot newParent)
    {
        if (!Block.Value)
            return true;
        int depth = DepthBelow(target);
        return depth < 0 || depth > MaxDepth.Value;
    }

    // hops from this slot down to the target. -1 when it isn't under us, happens when the guard's climb hits a cousin
    // block, not an ancestor
    private int DepthBelow(Slot? target)
    {
        var own = Slot;
        if (own == null || target == null)
            return -1;

        int depth = 0;
        for (var slot = target; slot != null && !slot.IsDestroyed; slot = slot.Parent)
        {
            if (ReferenceEquals(slot, own))
                return depth;
            depth++;
        }
        return -1;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.State, Block.Value ? GrabLocale.Blocking : GrabLocale.Off);
        InspectorStats.AddRow(ui, GrabLocale.Reach,
            MaxDepth.Value == int.MaxValue ? GrabLocale.WholeSubtree : GrabLocale.LevelsDown(MaxDepth.Value));
    }
}
