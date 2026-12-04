// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Import;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// shortcut into the Worlds screen close path. confirm, fallback world and focus hand-off live there, don't duplicate them
[ComponentCategory("Hidden")]
public sealed class LeaveWorldWidgetPreset : ActionWidgetPreset
{
    protected override string Title => WidgetLocale.LeaveWorld.Resolve();
    protected override string? Icon => "leave";
    protected override color IconTint => ActionColour.Destroy;

    protected override string? Unavailable
    {
        get
        {
            var world = FocusedWorld;
            if (world == null)
                return WidgetLocale.NoWorld.Resolve();
            return IsLocalHome(world) ? WidgetLocale.YouAreHome.Resolve() : null;
        }
    }

    protected override void Invoke()
    {
        var world = FocusedWorld;
        var dash = Dash;
        if (world == null || dash == null || IsLocalHome(world))
            return;
        foreach (var screen in dash.Screens)
        {
            if (screen is WorldsScreen worlds)
            {
                worlds.CloseWorld(world);
                return;
            }
        }
    }
}
