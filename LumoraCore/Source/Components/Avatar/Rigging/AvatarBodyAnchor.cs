// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarBodyAnchor : Component, IAvatarEquippable, IAvatarEquipReceiver
{
    public readonly Sync<BodyNode> Node = new();

    [OldName("DestroyOnDequip")]
    public readonly Sync<bool> DestroyOnUnequip = new();

    private AvatarSocket _equippingSlot = null!;

    // IAvatarEquippable

    BodyNode IAvatarEquippable.Node => Node.Value;
    public bool IsEquipped => _equippingSlot != null;
    public int EquipPriority => 0;
    public AvatarSocket CurrentSocket => _equippingSlot;
    public IEnumerable<BodyNode> ConflictingNodes => System.Array.Empty<BodyNode>();
    public User AllowedEquipUser { get; private set; } = null!;

    public override void OnInit()
    {
        base.OnInit();
        // BodyNode.NONE might not be enum value 0 so set it explicitly
        Node.Value = BodyNode.NONE;
    }

    public void Equip(AvatarSocket slot)
    {
        _equippingSlot = slot;
        LumoraLogger.Debug($"AvatarBodyAnchor: Equipped {Node.Value} to slot on '{slot.Slot.SlotName.Value}'");
    }

    public void Unequip()
    {
        _equippingSlot = null!;
        LumoraLogger.Debug($"AvatarBodyAnchor: Unequipped {Node.Value}");
        if (DestroyOnUnequip.Value)
            Slot.Destroy();
    }

    public void AllowEquip(User user)
    {
        AllowedEquipUser = user;
    }

    // IAvatarEquipReceiver

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot) { }

    public void OnUnequip(AvatarSocket slot) { }
}

