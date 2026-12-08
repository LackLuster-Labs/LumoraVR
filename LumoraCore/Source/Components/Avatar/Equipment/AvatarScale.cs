// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarScale : Component, IAvatarEquipReceiver
{
    public readonly Sync<float> Scale;
    public readonly Sync<bool> ApplyOnEquip;

    // socket state replicates but equip callbacks only run on the equipping machine
    // derived so late joiners and scripts also see the worn avatar's default scale
    public bool IsWorn => OwnParts.Above<AvatarForm>(Slot)?.Wearer != null;

    public AvatarScale()
    {
        Scale = new Sync<float>(this, 1f);
        ApplyOnEquip = new Sync<bool>(this, true);
    }

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        if (IsWorn && Enabled.Value && Slot.IsActive && ApplyOnEquip.Value
            && float.IsFinite(Scale.Value) && Scale.Value > 0f
            && slot?.Slot?.ActiveUserRoot is { IsDestroyed: false } root)
            root.ScaleTo(Scale.Value, 0f);
    }

    public void OnUnequip(AvatarSocket slot) { }

    // worn avatar's scale, or 1
    public static float DefaultFor(UserRoot? root)
    {
        if (root?.Slot is not { IsDestroyed: false } slot)
            return 1f;
        foreach (var scale in OwnParts.Components<AvatarScale>(slot))
        {
            if (scale.IsWorn && scale.Enabled.Value && scale.Slot.IsActive
                && float.IsFinite(scale.Scale.Value) && scale.Scale.Value > 0f)
                return scale.Scale.Value;
        }
        return 1f;
    }
}
