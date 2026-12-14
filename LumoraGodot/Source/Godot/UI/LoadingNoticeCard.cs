// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using System;
using Lumora.Core.Components.UI;

namespace Lumora.Source.Godot.UI;

public partial class LoadingNoticeCard : PanelContainer
{
    private Label _heading = null!;
    private Label _subject = null!;
    private Label _detail = null!;
    private Label _percent = null!;
    private ProgressBar _progress = null!;
    private StyleBoxFlat _panelStyle = null!;
    private StyleBoxFlat _fillStyle = null!;
    private LoadingReadout? _readout;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        _panelStyle = Rounded(LoadingScreen.ThemeColor(DashTheme.Panel.WithAlpha(0.96f)), 12);
        _panelStyle.SetBorderWidthAll(1);
        _panelStyle.ContentMarginLeft = _panelStyle.ContentMarginRight = 16;
        _panelStyle.ContentMarginTop = _panelStyle.ContentMarginBottom = 12;
        AddThemeStyleboxOverride("panel", _panelStyle);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 6);
        AddChild(column);
        var header = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        header.AddThemeConstantOverride("separation", 12);
        column.AddChild(header);
        _heading = AddLabel(header, "Heading", 14, DashTheme.AccentHover);
        _heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _heading.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _percent = AddLabel(header, "Percent", 14, DashTheme.Text);
        _percent.HorizontalAlignment = HorizontalAlignment.Right;
        _subject = AddLabel(column, "Subject", 19, DashTheme.Text);
        _subject.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _subject.MaxLinesVisible = 2;
        _subject.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _detail = AddLabel(column, "Detail", 14, DashTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.MaxLinesVisible = 4;
        _detail.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        _progress = new ProgressBar
        {
            Name = "Progress",
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(0, 6),
            ShowPercentage = false,
            MaxValue = 100,
        };
        _fillStyle = Rounded(LoadingScreen.ThemeColor(DashTheme.Accent), 3);
        _progress.AddThemeStyleboxOverride("background", Rounded(LoadingScreen.ThemeColor(DashTheme.SurfaceHover), 3));
        _progress.AddThemeStyleboxOverride("fill", _fillStyle);
        column.AddChild(_progress);
    }

    public void SetReadout(LoadingReadout? readout)
    {
        Visible = readout != null;
        if (_readout == readout)
            return;
        _readout = readout;
        if (readout == null)
            return;

        var tone = LoadingScreen.ThemeColor(readout.Failed ? DashTheme.Negative
            : readout.Complete ? DashTheme.Positive : DashTheme.AccentHover);
        _panelStyle.BorderColor = new Color(tone.R, tone.G, tone.B, 0.65f);
        _fillStyle.BgColor = tone;
        _heading.AddThemeColorOverride("font_color", tone);
        _heading.Text = readout.Heading;
        _subject.Text = readout.Subject;
        _subject.Visible = !string.IsNullOrEmpty(readout.Subject);
        _detail.Text = readout.Detail;
        _detail.Visible = !string.IsNullOrEmpty(readout.Detail);
        _percent.Visible = _progress.Visible = !readout.Failed;
        float progress = float.IsFinite(readout.Progress) ? Math.Clamp(readout.Progress, 0f, 1f) : 0f;
        _percent.Text = $"{(int)MathF.Floor(progress * 100f)}%";
        _progress.Value = progress * 100f;
    }

    private static Label AddLabel(Node parent, string name, int size, Lumora.Core.Math.color color)
    {
        var label = new Label { Name = name, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", LoadingScreen.ThemeColor(color));
        parent.AddChild(label);
        return label;
    }

    private static StyleBoxFlat Rounded(Color color, int radius) => new()
    {
        BgColor = color,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
    };
}
