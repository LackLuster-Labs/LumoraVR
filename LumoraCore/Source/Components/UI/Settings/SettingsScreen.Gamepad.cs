// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string PadPath = "controls.pad";

    private static readonly LocaleText PadTitle = "Settings.Controls.Gamepad".AsLocale("Gamepad");
    private static readonly LocaleText ConnectedLabel = "Settings.Controls.Connected".AsLocale("Connected");

    private void BuildGamepadPage()
    {
        _entries.Add(PadPath, new ListingLabel("pad.now", ConnectedLabel, () => PadIn
            ? DescribePad()
            : "Settings.Controls.Gamepad.Hint".AsLocale("Nothing yet. Plug in or pair a gamepad and it works right away. Until then, Change picks its buttons from a list").Resolve())
        {
            Kind = KindProse,
        });
        AddHaptics(PadPath);
        // pad look stick on a screen only, a headset turns with its own stick and Turn
        if (DrawsOwnScreen)
        {
            Slider(PadPath, "sticklook", "Settings.Controls.StickLookSpeed".AsLocale("Stick Look Speed"), SettingsCatalog.StickLookSpeed,
                () => EngineSettings.StickLookSpeed, v => EngineSettings.StickLookSpeed = v, v => $"{v:0.00}x");
            Toggle(PadPath, "invertsticklook", "Settings.Controls.InvertStickLook".AsLocale("Invert Stick Look"),
                () => EngineSettings.InvertStickLook, v => EngineSettings.InvertStickLook = v,
                "Settings.Controls.InvertStickLook.Hint".AsLocale("Push the look stick up to look down"));
        }
        AddSheet(BindPage.Pad, PadPath, "Settings.Controls.Gamepad.Reset".AsLocale("Every bind on the gamepad goes back to how it shipped. The other devices stay as they are"));
    }

    private static bool PadIn => Engine.Current?.InputInterface?.Gamepad is { IsConnected: true };

    private static string DescribePad()
    {
        var input = Engine.Current?.InputInterface;
        if (!PadIn)
            return NothingIn.Resolve();
        string name = input!.Gamepad!.DeviceName;
        int count = input.GetGamepadDriver()?.ConnectedPadCount ?? 1;
        return count > 1 ? "Settings.Controls.Gamepad.Idle".AsLocale("{0} (+{1} idle)", name, count - 1).Resolve() : name;
    }

    // one strength for everything that buzzes, so a pad and a pair of controllers show the same one
    private void AddHaptics(string path)
        => Slider(path, "haptics", "Settings.Controls.Haptics".AsLocale("Haptics"), SettingsCatalog.HapticsStrength,
            () => EngineSettings.HapticsStrength, v => EngineSettings.HapticsStrength = v,
            v => v <= 0.001f ? OffLabel.Resolve() : $"{v * 100f:0}%").DetailText =
            "Settings.Controls.Haptics.Hint".AsLocale("How hard a gamepad and VR controllers buzz");
}
