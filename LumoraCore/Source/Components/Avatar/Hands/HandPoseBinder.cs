// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;

namespace Lumora.Core.Components.Avatar;

// written by the machine doing the equip not the authority, only that machine gets the equip event -xlinka
[ComponentCategory("Users/Avatar/Hands")]
public class HandPoseBinder : Component, IAvatarEquipReceiver
{
    public readonly SyncRef<HandPoseDriver> TargetPoser = null!;

    public readonly SyncRef<HandPoseMultiplexer> TargetMultiplexer = null!;

    public readonly Sync<Chirality> Side = new();

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        if (!MayWriteHere())
            return;
        var info = slot?.Slot?.ActiveUserRoot?.GetRegisteredComponent<UserHandPoseInfo>();
        Bind(info?.HandPoseSource.Target);
    }

    public void OnUnequip(AvatarSocket slot)
    {
        if (!MayWriteHere())
            return;
        Bind(null);
    }

    private bool MayWriteHere()
    {
        var world = World;
        if (world == null || Slot == null)
            return false;
        return Slot.HostSetsUp || Slot.IsUnderLocalUser || Slot.IsMintedHere;
    }

    private void Bind(IHandPoseSourceComponent? source)
    {
        var multiplexer = TargetMultiplexer?.Target;
        if (multiplexer != null && !multiplexer.IsDestroyed)
        {
            if (multiplexer.Sources.Count == 0)
                multiplexer.Sources.Add(source);
            else
                multiplexer.Sources[0] = source;
            return;
        }

        var poser = TargetPoser?.Target
                    ?? Slot?.GetComponent<HandPoseDriver>()
                    ?? OwnParts.Component<HandPoseDriver>(Slot);
        if (poser != null)
            poser.PoseSource.Target = source!;
    }
}
