// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string KeysPath = "controls.keys";

    private static readonly LocaleText KeysTitle = "Settings.Controls.Keys".AsLocale("Keyboard & Mouse");
    private static readonly LocaleText KeysNow = "Settings.Controls.Keys.Now".AsLocale("Ready to use");
    private static readonly LocaleText KeysNowMobile = "Settings.Controls.Keys.NowMobile".AsLocale("Works as soon as you connect one");

    private void BuildKeyboardPage()
    {
        // a phone or a standalone headset has neither until one is paired
        if (Engine.IsMobilePlatform)
            _entries.Add(KeysPath, new ListingLabel("keys.now", ConnectedLabel, KeysNowMobile.Resolve) { Kind = KindProse });
        AddPhysicsGrab(KeysPath);
        AddSheet(BindPage.Keys, KeysPath, "Settings.Controls.Keys.Reset".AsLocale("Every bind on the keyboard and mouse goes back to how it shipped. The other devices stay as they are"));
    }

    // counts for mouse grabs and hand grabs, so both pages add this row
    private void AddPhysicsGrab(string path)
        => Toggle(path, "physicsgrab", Interaction.PhysicsGrabLocale.Setting,
            () => EngineSettings.PhysicsGrab, v => EngineSettings.PhysicsGrab = v, Interaction.PhysicsGrabLocale.SettingHint);
}
