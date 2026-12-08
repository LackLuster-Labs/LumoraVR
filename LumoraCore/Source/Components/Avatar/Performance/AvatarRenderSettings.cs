// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarRenderSettings : Component, IRenderSettingsSource, IAvatarEquipReceiver
{
    public readonly Sync<float?> NearClip = new();

    public readonly Sync<float?> FarClip = new();

    float? IRenderSettingsSource.NearClip => NearClip.Value;

    float? IRenderSettingsSource.FarClip => FarClip.Value;

    public void OnPreEquip(AvatarSocket slot) { }

    public void OnEquip(AvatarSocket slot)
    {
        var userRoot = slot?.Slot?.ActiveUserRoot;
        if (userRoot == null || userRoot.IsDestroyed)
            return;
        userRoot.RenderSettings.Target = this;
    }

    public void OnUnequip(AvatarSocket slot)
    {
        var userRoot = slot?.Slot?.ActiveUserRoot;
        if (userRoot == null || userRoot.IsDestroyed)
            return;
        if (userRoot.RenderSettings.Target == this)
            userRoot.RenderSettings.Target = null!;
    }

    public override void OnDestroy()
    {
        // a worn avatar deleted outright never gets an unequip, clear the root's ref so it doesn't point at a dead source
        var userRoot = Slot?.ActiveUserRoot;
        if (userRoot != null && !userRoot.IsDestroyed && userRoot.RenderSettings.Target == this)
            userRoot.RenderSettings.Target = null!;
        base.OnDestroy();
    }
}
