// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class NameplatesWidgetPreset : ToggleWidgetPreset
{
    public const float CardHeight = 54f;

    private EngineSettings.NameplateVisibilityMode _visibleMode = EngineSettings.NameplateVisibilityMode.ShowAll;

    protected override string Title => "Widget.Nameplates.Title".AsLocale("Nameplates").Resolve();
    protected override string? Icon => "friends";
    protected override color IconTint => ActionColour.Of(ActionColour.Selection);
    protected override bool StateLine => true;
    protected override int StateRevision => (int)EngineSettings.Nameplates;

    protected override bool Value
    {
        get
        {
            var mode = EngineSettings.Nameplates;
            if (mode == EngineSettings.NameplateVisibilityMode.HideAll)
                return false;
            _visibleMode = mode;
            return true;
        }
        set
        {
            if (!value && EngineSettings.Nameplates != EngineSettings.NameplateVisibilityMode.HideAll)
                _visibleMode = EngineSettings.Nameplates;
            EngineSettings.Nameplates = value ? _visibleMode : EngineSettings.NameplateVisibilityMode.HideAll;
        }
    }

    protected override string StateText(bool on) => (EngineSettings.Nameplates switch
    {
        EngineSettings.NameplateVisibilityMode.HideAll => "Widget.Nameplates.Hidden".AsLocale("Hidden; chat bubbles stay visible"),
        EngineSettings.NameplateVisibilityMode.HideFriends => "Widget.Nameplates.NonFriends".AsLocale("Non-friends only"),
        EngineSettings.NameplateVisibilityMode.HideNonFriends => "Widget.Nameplates.Friends".AsLocale("Friends only"),
        _ => "Widget.Nameplates.Everyone".AsLocale("Everyone"),
    }).Resolve();
}
