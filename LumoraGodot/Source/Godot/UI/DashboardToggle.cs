// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Godot.Hooks;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.UI;

public partial class DashboardToggle : Node
{
    private static DashboardToggle? _instance;
    private UserspaceDashboard _dashboard = null!;

    public static DashboardToggle? Instance => _instance;
    public static bool IsDashboardVisible { get; private set; }

    // action edge can land a frame after the raw key event so a consumed back-out latches and eats the next edge
    // timeout covers the toggle rebound off Escape where no edge arrives, fiddly as fuck -xlinka
    private bool _escapeConsumedByScreen;
    private double _escapeConsumedAge;
    private const double EscapeConsumeWindow = 0.35;

    public override void _Ready()
    {
        base._Ready();
        _instance = this;
        IsDashboardVisible = false;
        AddChild(new SettingsApplier { Name = "SettingsApplier" });
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouseBtn && mouseBtn.Pressed)
        {
            if (TryGetDashboard(out var dashboard) && dashboard.IsOpen.Value)
            {
                float delta = 0f;
                if (mouseBtn.ButtonIndex == MouseButton.WheelUp) delta = 1f;
                else if (mouseBtn.ButtonIndex == MouseButton.WheelDown) delta = -1f;
                if (delta != 0f)
                {
                    // a carried window slides on the wheel, so the wheel must reach the mouse driver unhandled
                    if (Lumora.Core.Components.UserInputState.FocusedScrollWheelCaptured)
                        return;
                    if (dashboard.FeedAxis(new Lumora.Core.Math.float2(0f, delta)))
                        GetViewport()?.SetInputAsHandled();
                    return;
                }
            }
        }

        if (@event is not InputEventKey key || !key.Pressed)
            return;

        // escape only stops a middle-button scroll here, no screen backs out and the dash stays
        // left unhandled so the keyboard still sees the key that ends the scroll
        if (key.Keycode == Key.Escape && Lumora.Core.Components.Interaction.DesktopAutoscroll.IsActive)
        {
            _escapeConsumedByScreen = true;
            _escapeConsumedAge = 0.0;
            return;
        }

        // Helio fields consume the keyboard driver, feeding the dash too edits its search box behind the focused field or
        // swallows the typed text
        if (Helio.UI.TextInput.Focused is { IsDestroyed: false })
            return;

        if (key.Keycode == Key.Escape)
        {
            // escape inside an open dash backs out of the current screen. only that part is here,
            // the open/close toggle is an action polled in _Process so it can be rebound and a pad's Start reaches it too
            if (TryGetDashboard(out var escDash) && (escDash.IsOpen.Value || escDash.PanelTakesKeys) && escDash.FeedEscape())
            {
                _escapeConsumedByScreen = true;
                _escapeConsumedAge = 0.0;
                GetViewport()?.SetInputAsHandled();
                return;
            }
            return;
        }

        // a phone keyboard holding a field sends its keys in order through the link, taking them here too would type
        // everything twice
        if (Lumora.Source.Godot.Input.Drivers.GodotKeyboardDriver.TextSink != null)
            return;

        if (TryGetDashboard(out var dash) && (dash.IsOpen.Value || dash.PanelTakesKeys))
        {
            // Ctrl with Alt is AltGr on many layouts and still types its character -xlinka
            bool shortcut = (key.CtrlPressed || key.MetaPressed) && !key.AltPressed && key.Keycode >= Key.A && key.Keycode <= Key.Z;
            if (shortcut)
            {
                if (!key.Echo && (key.Keycode == Key.V || key.Keycode == Key.C))
                {
                    if (dash.FeedKey(key.Keycode == Key.V ? DashboardKey.Paste : DashboardKey.Copy))
                        GetViewport()?.SetInputAsHandled();
                }
                return;
            }
            if (key.Keycode == Key.Backspace)
            {
                if (dash.FeedSearchBackspace())
                    GetViewport()?.SetInputAsHandled();
                return;
            }
            if (key.Keycode == Key.Enter || key.Keycode == Key.KpEnter)
            {
                if (dash.FeedEnter())
                    GetViewport()?.SetInputAsHandled();
                return;
            }
            long ch = key.Unicode;
            if (ch >= 32 && ch != 127 && System.Text.Rune.IsValid((int)ch))
            {
                bool consumed = false;
                foreach (char c in char.ConvertFromUtf32((int)ch))
                    consumed |= dash.FeedSearchChar(c);
                if (consumed)
                    GetViewport()?.SetInputAsHandled();
            }
        }
    }

    public override void _Process(double delta)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("DashboardToggle");
        // the dash toggle is the one action that has to survive its own set being blocked, the menu set asserts itself
        // while the dash is open
        // and sits at the top of the priority order so it keeps evaluating and the same control closes what it opened
        if (_escapeConsumedByScreen)
        {
            _escapeConsumedAge += delta;
            if (_escapeConsumedAge > EscapeConsumeWindow)
                _escapeConsumedByScreen = false;
        }

        if (Lumora.Core.Engine.Current?.InputInterface?.Actions?.Menu.ToggleDashboard.Pressed == true)
        {
            if (_escapeConsumedByScreen)
                _escapeConsumedByScreen = false;
            else
                ToggleDashboard();
        }

        IsDashboardVisible = TryGetDashboard(out var dashboard) && dashboard.IsOpen.Value;
        HandlePad(IsDashboardVisible || dashboard?.PanelTakesKeys == true ? dashboard : null, delta);
    }

    private const float PadScrollNotchesPerSecond = 10f;

    private void HandlePad(UserspaceDashboard? dash, double delta)
    {
        var menu = Lumora.Core.Engine.Current?.InputInterface?.Actions?.Menu;
        if (menu == null)
            return;

        if (menu.Back.Pressed)
        {
            if (Helio.UI.TextInput.Focused is { IsDestroyed: false } field)
                field.Unfocus();
            else if (dash != null && !dash.FeedEscape() && dash.IsOpen.Value)
                HideDashboard();
        }

        if (dash == null || !dash.IsOpen.Value)
            return;
        var scroll = menu.Scroll.Value;
        if (scroll.x == 0f && scroll.y == 0f)
            return;
        float rate = PadScrollNotchesPerSecond * (float)delta * scroll.Length;
        if (Lumora.Core.Components.UserInputState.FocusedScrollWheelCaptured)
            return;
        dash.FeedAxis(new Lumora.Core.Math.float2(scroll.x * rate, scroll.y * rate));
    }

    public void ToggleDashboard()
    {
        if (!TryGetDashboard(out var dashboard))
        {
            LumoraLogger.Warn("DashboardToggle: UserspaceDashboard not found.");
            IsDashboardVisible = false;
            return;
        }

        if (dashboard.IsOpen.Value)
            HideDashboard();
        else
            ShowDashboard();
    }

    public void ShowDashboard()
    {
        if (!TryGetDashboard(out var dashboard))
        {
            LumoraLogger.Warn("DashboardToggle: Cannot show dashboard, UserspaceDashboard not found.");
            IsDashboardVisible = false;
            return;
        }

        dashboard.Open();
        IsDashboardVisible = true;
        // mouse stays captured, it steers the hand laser over the world-space dash surface, not an OS cursor over a flat blit
    }

    public void HideDashboard()
    {
        if (TryGetDashboard(out var dashboard))
        {
            dashboard.Close();
        }

        IsDashboardVisible = false;
        // no capture here, the mouse driver takes the mouse back next frame, and only for a focused window
    }

    private bool TryGetDashboard(out UserspaceDashboard dashboard)
    {
        if (_dashboard != null && !_dashboard.IsDestroyed)
        {
            dashboard = _dashboard;
            return true;
        }

        _dashboard = Lumora.Core.Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot?.GetComponentInChildren<UserspaceDashboard>(true)!;
        dashboard = _dashboard!;
        return dashboard != null && !dashboard.IsDestroyed;
    }

    public override void _ExitTree()
    {
        if (_instance == this)
        {
            _instance = null;
        }

        IsDashboardVisible = false;
        base._ExitTree();
    }
}
