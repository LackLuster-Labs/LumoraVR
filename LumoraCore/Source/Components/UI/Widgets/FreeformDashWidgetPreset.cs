// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class FreeformDashWidgetPreset : ToggleWidgetPreset
{
    protected override string Title => WidgetLocale.FreeformDash.Resolve();
    protected override string? Icon => "freeform";
    protected override color IconTint => ActionColour.Of(ActionColour.Freeform);

    protected override bool Value
    {
        get => UserspaceDashboard.LocalInstance?.Freeform.Value ?? false;
        set => UserspaceDashboard.LocalInstance?.SetFreeform(value);
    }
}
