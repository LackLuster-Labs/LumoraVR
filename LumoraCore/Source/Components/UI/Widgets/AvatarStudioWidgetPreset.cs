// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Import;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class AvatarStudioWidgetPreset : ActionWidgetPreset
{
    protected override string Title => WidgetLocale.AvatarStudio.Resolve();
    protected override string? Icon => "avatar";
    protected override color IconTint => ActionColour.Of(ActionColour.AvatarStudio);

    // second press destroys the studio and the work in it, so act on release
    protected override bool CardActsOnRelease => true;

    protected override string? Unavailable
    {
        get
        {
            var world = FocusedWorld;
            if (world?.RootSlot == null)
                return WidgetLocale.NoWorld.Resolve();
            if (!world.AllowsItemSpawning
                || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
                return WidgetLocale.SpawningOff.Resolve();
            return null;
        }
    }

    protected override void Invoke()
    {
        var world = FocusedWorld;
        if (world?.RootSlot == null)
            return;

        var existing = world.RootSlot.GetComponentInChildren<Lumora.Core.Components.Avatar.AvatarStudio>();
        if (existing != null && !existing.IsDestroyed)
        {
            existing.Slot.Destroy();
            return;
        }

        float3 position;
        floatQ rotation;
        var userRoot = world.LocalUser?.Root;
        if (userRoot?.HeadSlot != null)
        {
            // -Z aka Backward is the view direction in our head convention, +Z is behind you, dont ask
            position = userRoot.HeadPosition + userRoot.HeadRotation * (float3.Backward * 1.25f);
            rotation = userRoot.HeadRotation;
        }
        else
        {
            position = new float3(0f, 1f, 1.25f);
            rotation = floatQ.Identity;
        }

        using var own = world.EnterSpawnAllocation();
        var slot = world.RootSlot.AddSlot("Avatar Studio");
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        slot.AttachComponent<Lumora.Core.Components.Avatar.AvatarStudio>();
    }
}
