// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarContextActions : ContextMenuOffer
{
    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        var userRoot = Slot?.ActiveUserRoot;
        var manager = userRoot?.GetRegisteredComponent<AvatarEquipManager>();
        if (manager == null)
            return;

        var avatarRoot = FindAvatarRoot(context?.Target);

        if (avatarRoot != null && !avatarRoot.IsEquipped && avatarRoot.Slot != manager.CurrentAvatar.Target && !EquipBlock.Blocks(avatarRoot.Slot))
        {
            var targetSlot = avatarRoot.Slot;
            page.AddItem(new ContextMenuItem
            {
                Colour = RingColour.EquipAvatar,
                IconPath = "avatar",
                Label = AvatarLocale.Equip.Resolve(),
                Hint = RingHints.WearAvatar.Resolve(),
                FillColor = new[] { 0.14f, 0.30f, 0.18f, 0.92f },
                OnPressed = _ =>
                {
                    if (!manager.EquipAvatar(targetSlot, byHand: true))
                        LumoraLogger.Warn("AvatarContextActions: Equip failed");
                },
            });
        }

    }

    // stops at user roots so worn avatars don't offer this
    private static AvatarForm? FindAvatarRoot(Slot? hit)
    {
        var current = hit;
        while (current != null)
        {
            var root = current.GetComponent<AvatarForm>();
            if (root != null)
                return root;
            if (current.GetComponent<UserRoot>() != null)
                return null;
            current = current.Parent;
        }
        return null;
    }
}
