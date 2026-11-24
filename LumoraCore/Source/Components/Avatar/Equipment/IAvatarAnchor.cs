// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Core.Components.Avatar;

public interface IAvatarAnchor
{
    Component Component { get; }

    bool IsOccupied { get; }

    User? AnchoredUser { get; }

    bool Highlight { get; set; }

    bool CanAnchor(User user);

    // true when held. only call on that users peer, no peer gets to move another users body
    bool Anchor(User user);

    bool Release();
}

public interface IAvatarAnchorUserFilter
{
    bool CanAnchor(User user);
}

public static class AnchorFilters
{
    public static bool Allow(Slot? slot, User? user)
    {
        if (user == null || user.IsDestroyed)
            return false;
        if (slot == null || slot.IsDestroyed)
            return true;

        foreach (var component in slot.GetComponents<Component>())
        {
            if (component is not IAvatarAnchorUserFilter filter || component.IsDestroyed || !component.Enabled.Value)
                continue;
            try
            {
                if (!filter.CanAnchor(user))
                    return false;
            }
            catch (System.Exception ex)
            {
                Logging.Logger.Error($"AnchorFilters: a filter threw, refusing: {ex.Message}");
                return false;
            }
        }
        return true;
    }
}
