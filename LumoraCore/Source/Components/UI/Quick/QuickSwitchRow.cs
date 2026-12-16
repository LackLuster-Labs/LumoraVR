// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class QuickSwitchRow
{
    private const float Inset = 14f;
    private const float PadY = 9f;
    private const float LabelLine = 18f;
    private const float HintLine = 15f;
    private const float HintSize = 12f;
    private const float WordsRight = Inset + ToggleSwitch.TrackWidth + 12f;

    private static readonly SettingsRowFit Fit = new();

    public readonly Slot Slot;
    public readonly Button Button;
    private readonly ToggleSwitch _switch;
    private readonly Func<bool> _read;
    private readonly Text? _hint;
    private readonly Dashboard _dash;

    public bool Value => _read();

    private QuickSwitchRow(Slot slot, Button button, ToggleSwitch toggle, Func<bool> read, Text? hint, Dashboard dash)
    {
        Slot = slot;
        Button = button;
        _switch = toggle;
        _read = read;
        _hint = hint;
        _dash = dash;
    }

    public static QuickSwitchRow Build(Dashboard dash, Slot host, in LocaleText label, in LocaleText hint, Func<bool> read, Action<bool> write)
    {
        host.AttachComponent<DrawBatchRoot>();
        var panel = SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        var top = new float2(0f, 1f);
        bool hinted = !string.IsNullOrEmpty(hint.Resolve());
        var name = SettingsUI.Label(host, "Label", semibold, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            hinted ? top : float2.Zero, float2.One, new float2(Inset, hinted ? -(PadY + LabelLine) : 0f), new float2(-WordsRight, hinted ? -PadY : 0f)).Shrinks();
        LocaleTextRegistry.Bind(name, label);
        name.HitTarget.Value = false;
        Text? detail = null;
        if (hinted)
        {
            detail = SettingsUI.Label(host, "Hint", dash.Font.Target, HintSize, DashTheme.TextDim, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(Inset, 0f), new float2(-WordsRight, -(PadY + LabelLine + 1f)));
            detail.VerticalAlignment.Value = TextVerticalAlignment.Top;
            detail.WordWrap.Value = true;
            detail.Ellipsis.Value = false;
            LocaleTextRegistry.Bind(detail, hint);
            detail.HitTarget.Value = false;
        }
        var track = SettingsUI.Child(host, "Switch", new float2(1f, 0f), new float2(1f, 1f),
            new float2(-(Inset + ToggleSwitch.TrackWidth), 0f), new float2(-Inset, 0f));
        var toggle = ToggleSwitch.Build(track, dash.Font.Target, worded: false);
        var button = host.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        var row = new QuickSwitchRow(host, button, toggle, read, detail, dash);
        button.Clicked += (_, _) =>
        {
            write(!read());
            row.Refresh();
        };
        button.HoverEntered += _ => SettingsUI.SetFill(panel, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(panel, BigPaint.Card);
        row.Refresh();
        return row;
    }

    public float HeightFor(float width)
    {
        if (_hint == null)
            return PadY * 2f + LabelLine + 6f;
        int lines = Fit.MeasureLines(_dash.Font.Target, _hint.Content.Value, HintSize, MathF.Max(60f, width - Inset - WordsRight));
        return PadY * 2f + LabelLine + 1f + lines * HintLine;
    }

    public void Refresh() => _switch.SetValue(_read(), true);
}
