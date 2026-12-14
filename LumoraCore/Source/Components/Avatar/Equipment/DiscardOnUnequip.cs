// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class DiscardOnUnequip : Component, IAvatarEquipReceiver
{
    private bool _wasEquipped;

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot) { }

    public void OnUnequip(AvatarSocket slot)
    {
        if (World?.IsAuthority != true)
            return;

        Slot?.RunSynchronously(() =>
        {
            if (Slot != null && !Slot.IsDestroyed)
            {
                using (World?.DataModelPermissions?.EnterSystemBypass())
                    Slot.Destroy();
            }
        });
    }

    // OnUnequip only runs on the equipping machine and only the authority can destroy so the authority watches instead -xlinka
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World?.IsAuthority != true || Slot == null || Slot.IsDestroyed)
            return;

        bool equipped = PieceEquipped();
        if (_wasEquipped && !equipped)
        {
            using (World.DataModelPermissions?.EnterSystemBypass())
                Slot.Destroy();
            return;
        }
        _wasEquipped = equipped;
    }

    // wearer and authority can fill the socket at once so the piece can point at a socket holding something else -xlinka
    private bool PieceEquipped()
    {
        foreach (var component in Slot.Components)
        {
            if (component is IAvatarEquippable equippable && equippable.IsEquipped
                && ReferenceEquals(equippable.CurrentSocket?.Equipped.Target, equippable))
                return true;
        }
        return false;
    }
}
