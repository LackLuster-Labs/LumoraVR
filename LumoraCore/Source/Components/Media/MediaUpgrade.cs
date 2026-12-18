// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;

namespace Lumora.Core.Components.Media;

internal static class MediaUpgrade
{
    // removes the old controls of a saved player. objects a user attached to them move to the player and keep their place
    public static void TakeAway(Slot? old, Slot player)
    {
        if (old is not { IsDestroyed: false })
            return;
        var kept = new List<Slot>();
        Strangers(old, 0, kept);
        foreach (var slot in kept)
            slot.SetParent(player, preserveGlobalTransform: true);
        old.Destroy();
    }

    // everything we built in there has a RectTransform, so a child without one was attached by a user
    private static void Strangers(Slot slot, int depth, List<Slot> into)
    {
        foreach (var child in slot.Children)
        {
            if (child.GetComponent<RectTransform>() == null)
                into.Add(child);
            else if (depth < 8)
                Strangers(child, depth + 1, into);
        }
    }
}
