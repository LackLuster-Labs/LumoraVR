// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class BigScreenPage : QuickPage
{
    private Slot? _area;

    internal Type? Holds { get; set; }

    public DashboardScreen? Screen { get; private set; }

    public override LocaleText Title => LocaleText.Plain(Screen?.Label.Value ?? string.Empty);

    protected override void Build(Slot root, Dashboard dash)
    {
        _area = SettingsUI.Fill(root, "Screen");
        foreach (var screen in dash.Screens)
        {
            if (screen.GetType() == Holds)
                Screen = screen;
        }
    }

    protected override void OnShown()
    {
        if (Screen != null && _area != null)
            Menu?.Host(Screen, _area);
    }

    protected override void OnHidden() => Menu?.Unhost(Screen);
}
