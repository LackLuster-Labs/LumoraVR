// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// reads the setting live and keeps nothing of its own
internal sealed class QuickSwitchRow
{
    public const float Height = 52f;

    public readonly Slot Slot;
    public readonly Button Button;
    private readonly ToggleSwitch _switch;
    private readonly Func<bool> _read;

    public bool Value => _read();

    private QuickSwitchRow(Slot slot, Button button, ToggleSwitch toggle, Func<bool> read)
    {
        Slot = slot;
        Button = button;
        _switch = toggle;
        _read = read;
    }

    public static QuickSwitchRow Build(Dashboard dash, Slot host, in LocaleText label, in LocaleText hint, Func<bool> read, Action<bool> write)
    {
        host.AttachComponent<DrawBatchRoot>();
        var panel = SettingsUI.Panel(host, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusCard);
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        bool hinted = !string.IsNullOrEmpty(hint.Resolve());
        var lines = QuickCentre.Column(host, "Lines", 4f, 16f, ToggleSwitch.Width + 20f);
        var name = QuickCentre.Shrink(QuickCentre.Word(lines, "Label", semibold, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left));
        LocaleTextRegistry.Bind(name, label);
        if (hinted)
        {
            var detail = QuickCentre.Shrink(QuickCentre.Word(lines, "Hint", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim,
                TextHorizontalAlignment.Left));
            LocaleTextRegistry.Bind(detail, hint);
        }
        var switchHost = SettingsUI.Child(host, "Switch", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ToggleSwitch.Width + 6f), -14f), new float2(-6f, 14f));
        var toggle = ToggleSwitch.Build(switchHost, dash.Font.Target);
        var button = host.AttachComponent<Button>();
        var row = new QuickSwitchRow(host, button, toggle, read);
        button.Clicked += (_, _) =>
        {
            write(!read());
            row.Refresh();
        };
        button.HoverEntered += _ => SettingsUI.SetFill(panel, DashTheme.GlassCardHover);
        button.HoverExited += _ => SettingsUI.SetFill(panel, DashTheme.GlassCard);
        row.Refresh();
        return row;
    }

    public void Refresh() => _switch.SetValue(_read(), true);
}
