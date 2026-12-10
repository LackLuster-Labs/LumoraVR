// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickSettingsPage : QuickPage
{
    private SettingsScreen? _settings;

    public override LocaleText Title => QuickLocale.TabSettings;

    public SettingsScreen? Settings => _settings;

    protected override void Build(Slot root, Dashboard dash)
    {
        var host = SettingsUI.Fill(root, "Settings");
        _settings = host.AttachComponent<SettingsScreen>();
        _settings.Folded = true;
        _settings.Label.Value = QuickLocale.TabSettings.Resolve();
        _settings.ActiveColor.Value = ActionColour.Of(ActionColour.Settings);
    }

    protected override void OnShown() => _settings?.ShowScreen();

    protected override void OnHidden() => _settings?.HideScreen();
}
