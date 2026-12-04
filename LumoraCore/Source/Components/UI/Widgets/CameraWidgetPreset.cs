// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// Director owns the camera, a press makes it in the focused world, reopens a hidden panel or removes both when its
// already showing
[ComponentCategory("Hidden")]
public sealed class CameraWidgetPreset : ActionWidgetPreset
{
    private static CameraDirector? Director => CameraDirector.Local is { IsDestroyed: false } director ? director : null;

    protected override string Title => (Director is { Active: true } ? WidgetLocale.CameraOn : WidgetLocale.Camera).Resolve();
    protected override string? Icon => "camera";
    protected override color IconTint => ActionColour.Of(ActionColour.Camera);

    protected override string? Unavailable
    {
        get
        {
            // checks only gate spawning a camera, removing one is always allowed
            if (Director is { Active: true })
                return null;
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
        var director = Director;
        if (director == null)
            return;
        if (!director.Active)
        {
            director.Active = true;
            CameraPanel.Open();
        }
        else if (!CameraPanel.IsOpen)
        {
            CameraPanel.Open();
        }
        else
        {
            director.Active = false;
            CameraPanel.Remove();
        }
    }
}
