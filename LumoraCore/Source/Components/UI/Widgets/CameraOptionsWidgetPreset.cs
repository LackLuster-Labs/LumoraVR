// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class CameraOptionsWidgetPreset : DirectorWidgetPreset
{
    private const float TitleTop = 10f;
    private const float TitleHeight = 22f;
    private const float FirstRow = 38f;
    private const float RowPitch = 32f;

    public CameraOptionsWidgetPreset()
    {
        MinSize.Value = new float2(200f, 470f);
        PreferredSize.Value = new float2(230f, 500f);
        MaxSize.Value = new float2(420f, 700f);
    }

    protected override void Build(Widget widget, Slot root)
    {
        var title = Row(root, "Title", TitleTop, TitleHeight, Pad, Pad);
        LocaleTextRegistry.Bind(Label(title, "Text", string.Empty, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, float2.Zero, SemiboldFont), CameraWidgetLocale.Options);

        var rows = SettingsUI.Fill(root, "Rows", Pad, 0f, Pad, 0f);
        int row = 0;
        Option(rows, ref row, CameraWidgetLocale.AvoidWalls, d => d.AvoidOcclusion, (d, v) => d.AvoidOcclusion = v);
        Option(rows, ref row, CameraWidgetLocale.StayInWorld, d => d.KeepInWorld, (d, v) => d.KeepInWorld = v);
        Option(rows, ref row, CameraWidgetLocale.HandWobble, d => d.Wobble, (d, v) => d.Wobble = v);
        Option(rows, ref row, CameraWidgetLocale.AimAhead, d => d.AimAhead, (d, v) => d.AimAhead = v);
        Option(rows, ref row, CameraWidgetLocale.HideCamera, d => d.HideBody, (d, v) => d.HideBody = v);
        Option(rows, ref row, CameraWidgetLocale.EyesOnCamera, d => d.EyesOnCamera, (d, v) => d.EyesOnCamera = v);
        Option(rows, ref row, CameraWidgetLocale.HideNameplates, d => d.HideNameplates, (d, v) => d.HideNameplates = v);
        Option(rows, ref row, CameraWidgetLocale.HideLasers, d => d.HideLasers, (d, v) => d.HideLasers = v);
        Option(rows, ref row, CameraWidgetLocale.ShowView, d => d.ShowFrustum, (d, v) => d.ShowFrustum = v);
        Option(rows, ref row, CameraWidgetLocale.CameraAudio, d => d.AudioFromCamera, (d, v) => d.AudioFromCamera = v);
        Option(rows, ref row, CameraWidgetLocale.PhotoTimer, d => d.Timed, (d, v) => d.Timed = v);
        Option(rows, ref row, CameraWidgetLocale.ShowLive, d => d.ShowLive, (d, v) => d.ShowLive = v);

        var anchor = Row(rows, "NewAnchor", FirstRow + row * RowPitch + 8f, LineHeight, 0f, 0f);
        Chip(anchor, CameraWidgetLocale.NewAnchor, director => director.CreateAnchor(), live: director => director.Camera != null);

        Settle();
    }

    private void Option(Slot parent, ref int row, Lumora.Core.Localization.LocaleText label, Func<CameraDirector, bool> read,
        Action<CameraDirector, bool> write)
    {
        SwitchRow(parent, label.Fallback ?? string.Empty, label, FirstRow + row * RowPitch, read, write, showState: false);
        row++;
    }
}
