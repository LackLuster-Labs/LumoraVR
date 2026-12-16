// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// every device page has a file of its own next to this one - xlinka
public sealed partial class SettingsScreen
{
    private const string ControlsPath = "controls";

    private static readonly LocaleText ControlsTitle = "Settings.Category.Controls".AsLocale("Controls");

    private static InputBindingMap? BindingMap => Engine.Current?.InputInterface?.Actions;

    // the key listener and its lists work on the start page and every page under it
    private bool OnControls => _activeCategory == ControlsPath || PageAt(_activeCategory)?.Parent == ControlsPath;

    private void BuildControls()
    {
        Describe(ControlsPath, "Settings.Page.Controls.Blurb".AsLocale("What every key, button and stick does"));
        AddPage(ControlsPath, KeysPath, "keyboard", KeysTitle, "Settings.Page.Keyboard.Blurb".AsLocale("Press a key or mouse button here to change what it does"),
            now: () => (Engine.IsMobilePlatform ? KeysNowMobile : KeysNow).Resolve());
        AddPage(ControlsPath, PadPath, "gamepad", PadTitle, "Settings.Page.Gamepad.Blurb".AsLocale("The buttons and sticks of your gamepad"), now: DescribePad);
        AddPage(ControlsPath, VRPath, "vr-controller", VRTitle, "Settings.Page.VRControllers.Blurb".AsLocale("The buttons and sticks of your VR controllers"),
            now: DescribeControllers);
        AddPage(ControlsPath, VehiclePath, "flight-stick", VehicleTitle, "Settings.Page.Vehicles.Blurb".AsLocale("Sticks, wheels and pedals for flying and driving"),
            now: DescribeGearIn);
        Cards(ControlsPath);
        _entries.Add(ControlsPath, new ListingLabel("lastinput", "Settings.Controls.LastInput".AsLocale("Last input"), DescribeLastInput));
        _entries.Add(ControlsPath, new ListingAction("resetall", "Settings.Controls.ResetAll".AsLocale("Every control back to stock"))
        {
            Invoke = AskResetAll,
            ButtonLabel = "Settings.Controls.ResetAllButton".AsLocale("Reset All"),
            Destructive = true,
        });

        _sheets.Clear();
        BuildKeyboardPage();
        BuildGamepadPage();
        BuildVRPage();
        BuildVehicles();
    }

    private static readonly LocaleText NothingIn = "Settings.Vehicles.None".AsLocale("Nothing plugged in");

    private static string DescribeLastInput()
    {
        var map = BindingMap;
        if (map?.LastActivatedBinding is not { } binding)
            return "-";
        return BindWords.Of(map, binding);
    }

    private void AskResetAll()
        => ModalHost.Confirm(Slot,
            "Settings.Controls.ResetAll.Title".AsLocale("Reset every control?"),
            "Settings.Controls.ResetAll.Message".AsLocale("Every bind for the keyboard, the mouse, a gamepad and VR controllers goes back to how it shipped, and every stick, wheel and pedal you set up is forgotten and guessed again"),
            "Settings.Controls.ResetAllButton".AsLocale("Reset All"), () =>
            {
                if (IsDestroyed || BindingMap is not { } map)
                    return;
                map.ResetAllToDefaults();
                map.Vehicles.ForgetAll();
                PersistBindings();
                _entryView?.RefreshValues();
            });
}
