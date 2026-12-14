// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Audio;

namespace Lumora.Core.Components.Avatar;

// reference only, UserRoot already plays the voice from the wearers head
[ComponentCategory("Users/Avatar")]
public class WearerVoiceReference : Component, IAvatarEquipReceiver
{
    public readonly SyncRef<SyncRef<Component>> Target;

    public WearerVoiceReference()
    {
        Target = new SyncRef<SyncRef<Component>>(this);
    }

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        if (MayWriteHere())
            Point(slot?.Slot?.ActiveUserRoot?.GetRegisteredComponent<AvatarVoiceSource>()?.Source.Target);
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

    private void Point(Component? voice)
    {
        if (Target.Target is { IsDisposed: false } reference && reference.Target != voice)
            reference.Target = voice!;
    }
}
