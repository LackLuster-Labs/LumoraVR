// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
#if GODOT_PC

using System;
using Godot;
using Steamworks;
using SteamDeckPlatform = Lumora.Core.SteamDeckPlatform;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

public static class SteamDeckBridge
{
    private static bool _ready;
    private static Callback<FloatingGamepadTextInputDismissed_t>? _floatingDismissed;
    private static Callback<GamepadTextInputDismissed_t>? _modalDismissed;
    private static bool _wasFocused;
    private static bool _shown;
    private static bool _modal;
    private static Helio.UI.TextInput? _modalTarget;
    private static double _nextModeCheck;

    public static void Initialize()
    {
        // Frame uses the VR keyboard, not the Deck overlay keyboard - xlinka
        if (HeadsetDeviceMode.IsSteamFrame)
        {
            SteamDeckPlatform.ReportStandaloneHeadset();
            LumoraLogger.Log($"Device: {SteamDeckPlatform.Describe()}");
            return;
        }
        if (!SteamManager.Initialized)
        {
            LumoraLogger.Log($"Device: {SteamDeckPlatform.Describe()} (Steam not up)");
            return;
        }
        try
        {
            ReportMode();
            _floatingDismissed = Callback<FloatingGamepadTextInputDismissed_t>.Create(_ => OnFloatingDismissed());
            _modalDismissed = Callback<GamepadTextInputDismissed_t>.Create(OnModalDismissed);
            _ready = true;
            LumoraLogger.Log($"Device: {SteamDeckPlatform.Describe()}");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SteamDeckBridge: Steam's text input is unavailable: {ex.Message}");
        }
    }

    private static void ReportMode()
    {
#if STEAMWORKS_SDK165
        bool isDeck = OperatingSystem.IsLinux() && SteamUtils.IsRunningOnSteamHardware() == ESteamHardwareType.k_ESteamHardwareTypeSteamDeck;
#else
        bool isDeck = OperatingSystem.IsLinux() && SteamUtils.IsSteamRunningOnSteamDeck();
#endif
        SteamDeckPlatform.ReportSteam(isDeck, SteamUtils.IsSteamInBigPictureMode());
    }

    // once a frame after the engine update so it reads this frame's focus
    public static void Tick(InputInterface? input, Viewport? viewport)
    {
        if (!_ready || input?.Actions == null)
            return;

        double now = Time.GetTicksMsec() / 1000.0;
        if (now >= _nextModeCheck)
        {
            _nextModeCheck = now + 2.0;
            try
            {
                ReportMode();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"SteamDeckBridge: could not ask Steam for its mode: {ex.Message}");
                _ready = false;
                return;
            }
        }

        var map = input.Actions;
        bool focused = map.TextFocusHeld && !input.IsVRActive;
        if (!focused)
        {
            if (_shown)
                Dismiss(map);
            _wasFocused = false;
            return;
        }

        bool fresh = !_wasFocused;
        _wasFocused = true;
        // a Deck has touch and trackpads but no keys so its fields always get the on-screen keyboard
        // last device only decides on a TV where a real keyboard might exist. on a Deck the Enter that closes Steams
        // keyboard can land after it closes and read as a real keyboard forever, for fucks sake
        bool deck = SteamDeckPlatform.IsSteamDeck;
        if (_shown || !SteamDeckPlatform.InBigPicture || (!deck && map.HintDevice != InputDeviceKind.Gamepad))
            return;
        // keyboard dismissed with the field still focused, pressing the field again with pad, touch or trackpad
        // brings it back
        if (fresh || map.Menu.Click.Pressed || (deck && map.Right.Primary.Pressed))
            Show(input, viewport);
    }

    private static void Show(InputInterface input, Viewport? viewport)
    {
        var map = input.Actions;
        var field = Helio.UI.TextInput.Focused is { IsDestroyed: false } focused ? focused : null;
        bool multiline = field?.Multiline.Value == true;
        FieldRect(input, viewport, out int x, out int y, out int width, out int height);

        try
        {
            var floating = multiline
                ? EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeMultipleLines
                : EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeSingleLine;
            if (SteamUtils.ShowFloatingGamepadTextInput(floating, x, y, width, height))
            {
                _shown = true;
                _modal = false;
                map.SteamKeyboardShown = true;
                return;
            }

            string existing = field?.Text.Value ?? string.Empty;
            uint max = field != null && field.MaxLength.Value > 0 ? (uint)field.MaxLength.Value : 1024u;
            var mode = field?.Mask.Value == true ? EGamepadTextInputMode.k_EGamepadTextInputModePassword : EGamepadTextInputMode.k_EGamepadTextInputModeNormal;
            var lines = multiline ? EGamepadTextInputLineMode.k_EGamepadTextInputLineModeMultipleLines : EGamepadTextInputLineMode.k_EGamepadTextInputLineModeSingleLine;
            if (SteamUtils.ShowGamepadTextInput(mode, lines, string.Empty, max, existing))
            {
                _shown = true;
                _modal = true;
                _modalTarget = field;
                map.SteamKeyboardShown = true;
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SteamDeckBridge: could not show Steam's keyboard: {ex.Message}");
        }
    }

    private static void Dismiss(InputBindingMap map)
    {
        try
        {
            if (_modal)
                SteamUtils.DismissGamepadTextInput();
            else
                SteamUtils.DismissFloatingGamepadTextInput();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SteamDeckBridge: could not put Steam's keyboard away: {ex.Message}");
        }
        _shown = false;
        _modal = false;
        _modalTarget = null;
        map.SteamKeyboardShown = false;
    }

    private static void OnFloatingDismissed()
    {
        _shown = false;
        if (Lumora.Core.Engine.Current?.InputInterface?.Actions is { } map)
            map.SteamKeyboardShown = false;
    }

    // Steam calls back on main from its callback pump, outside any world update, so the text is written from inside
    // the field's own world
    private static void OnModalDismissed(GamepadTextInputDismissed_t result)
    {
        var target = _modalTarget;
        _shown = false;
        _modal = false;
        _modalTarget = null;
        if (Lumora.Core.Engine.Current?.InputInterface?.Actions is { } map)
            map.SteamKeyboardShown = false;
        if (!result.m_bSubmitted)
            return;

        string text;
        try
        {
            uint length = SteamUtils.GetEnteredGamepadTextLength();
            if (!SteamUtils.GetEnteredGamepadTextInput(out text, length + 1))
                return;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SteamDeckBridge: could not read what was typed: {ex.Message}");
            return;
        }

        if (target != null && !target.IsDestroyed && target.World != null)
        {
            target.World.RunSynchronously(() =>
            {
                if (target.IsDestroyed || !target.IsFocused)
                    return;
                target.SelectRange(0, target.Text.Value?.Length ?? 0);
                target.PasteText(text);
                if (!target.Multiline.Value || target.SubmitOnEnter.Value)
                    target.PressEnter();
            });
            return;
        }

        // dash screen field, takes typing one character at a time
        var dash = Lumora.Core.Components.UI.UserspaceDashboard.LocalInstance;
        if (dash == null || dash.IsDestroyed || dash.World == null)
            return;
        dash.World.RunSynchronously(() =>
        {
            if (dash.IsDestroyed)
                return;
            foreach (char c in text)
            {
                if (!char.IsControl(c))
                    dash.FeedSearchChar(c);
            }
        });
    }

    // field rect in window pixels so the keyboard opens clear of it
    private static void FieldRect(InputInterface input, Viewport? viewport, out int x, out int y, out int width, out int height)
    {
        var window = DisplayServer.WindowGetSize();
        float w = Math.Max(window.X, 1);
        float h = Math.Max(window.Y, 1);

        if (Lumora.Core.Components.Chat.DesktopChatBox.LocalInstance is { IsOpen: true, Input.IsFocused: true })
        {
            x = 0;
            y = (int)(h * 0.55f);
            width = (int)(w * 0.45f);
            height = (int)(h * 0.45f);
            return;
        }

        float fx = 0.5f, fy = 0.5f;
        if (input.PadCursor.Active)
        {
            fx = input.PadCursor.Position.x;
            fy = input.PadCursor.Position.y;
        }
        else if (input.IsDashboardOpen && viewport != null)
        {
            var size = viewport.GetVisibleRect().Size;
            var mouse = viewport.GetMousePosition();
            if (size.X > 0f && size.Y > 0f)
            {
                fx = mouse.X / size.X;
                fy = mouse.Y / size.Y;
            }
        }
        width = (int)(w * 0.4f);
        height = (int)(h * 0.08f);
        x = (int)Math.Clamp(fx * w - width * 0.5f, 0f, w - width);
        y = (int)Math.Clamp(fy * h - height * 0.5f, 0f, h - height);
    }
}
#endif
