// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// Only authority creates this marker and its injected copy. The entire copy is world content; controls and edits use world permissions.
[ComponentCategory("Hidden")]
public sealed class WorldInjected : Component
{
    // made by the host with a copy and still inside that copy on a user's body
    public static bool Covers(IWorldElement? element)
    {
        var made = MakerOf(element);
        if (made == null || !made.ReferenceID.IsAuthorityID)
            return false;
        var slot = made as Lumora.Core.Slot ?? (made as Component)?.Slot;
        var root = slot?.ActiveUserRoot?.Slot;
        if (slot == null || root == null)
            return false;
        for (var at = slot; at != null && !ReferenceEquals(at, root); at = at.Parent)
        {
            if (at.GetComponent<WorldInjected>() is { IsDestroyed: false } mark && mark.ReferenceID.IsAuthorityID)
                return true;
        }
        return false;
    }

    // a member counts as the component or slot it hangs off
    private static IWorldElement? MakerOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 8; depth++)
        {
            if (element is Lumora.Core.Slot or Component)
                return element;
            element = element switch
            {
                Networking.Sync.SyncElement member => member.Parent,
                Worker worker => worker.Parent,
                _ => null,
            };
        }
        return null;
    }
}
