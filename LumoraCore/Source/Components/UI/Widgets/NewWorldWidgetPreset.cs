// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Import;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// creating a world lives on the Worlds screen, so from a popped-out panel switch the dash there first - xlinka
[ComponentCategory("Hidden")]
public sealed class NewWorldWidgetPreset : ActionWidgetPreset
{
    protected override string Title => WidgetLocale.NewWorld.Resolve();
    protected override string? Icon => "new-world";
    protected override color IconTint => ActionColour.Of(ActionColour.NewWorld);

    protected override bool Primary => true;

    protected override void Invoke()
    {
        var dash = Dash;
        if (dash == null)
            return;
        foreach (var screen in dash.Screens)
        {
            if (screen is not WorldsScreen worlds)
                continue;
            dash.SwitchTo(worlds);
            worlds.OpenNewWorld();
            return;
        }
    }
}
