// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// the machine handling the equip points user references at the wearer and unequip clears them
// with AllUnderSlot References is what the subtree scan skips, otherwise its the list of references to set
[ComponentCategory("Users/Avatar")]
public class WearerReferences : Component, IAvatarEquipReceiver
{
    public readonly Sync<bool> AllUnderSlot;

    public readonly SyncRefList<SyncRef<User>> References;

    public WearerReferences()
    {
        AllUnderSlot = new Sync<bool>(this, false);
        References = new SyncRefList<SyncRef<User>>(this);
    }

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        if (MayWriteHere())
            Point(slot?.Slot?.ActiveUserRoot?.ActiveUser);
    }

    public void OnUnequip(AvatarSocket slot)
    {
        if (MayWriteHere())
            Point(null);
    }

    private bool MayWriteHere()
    {
        var world = World;
        if (world == null || Slot == null || IsDestroyed)
            return false;
        return Slot.HostSetsUp || Slot.IsUnderLocalUser || Slot.IsMintedHere;
    }

    private void Point(User? wearer)
    {
        if (!AllUnderSlot.Value)
        {
            foreach (var reference in References)
            {
                if (reference is { IsDisposed: false } && reference.Target != wearer)
                    reference.Target = wearer!;
            }
            return;
        }
        foreach (var component in OwnParts.Components<Component>(Slot))
        {
            for (int i = 0; i < component.SyncMemberCount; i++)
            {
                if (component.GetSyncMember(i) is SyncRef<User> reference && !References.Contains(reference) && reference.Target != wearer)
                    reference.Target = wearer!;
            }
        }
    }
}
