// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickCameraPage : QuickPage
{
    private const float HintTop = QuickTile.Height + 8f;
    private const float HintLine = 16f;
    private const float RowGap = 6f;

    private static readonly SettingsRowFit Fit = new();

    private QuickTile? _camera;
    private QuickTile? _photos;
    private Text? _hint;
    private Text? _heading;
    private string? _laidFor;
    private float _height;
    private readonly List<QuickSwitchRow> _rows = new();

    public override LocaleText Title => QuickLocale.TabCamera;
    public override float ContentHeight => _height;

    internal QuickTile? CameraTile => _camera;
    internal QuickTile? PhotosTile => _photos;
    internal IReadOnlyList<QuickSwitchRow> Rows => _rows;

    protected override void Build(Slot root, Dashboard dash)
    {
        var tiles = Cells(Band(root, "Tiles", 0f, QuickTile.Height), 2, 8f);
        _camera = QuickTile.Stacked(dash, tiles[0], "camera", ActionColour.Of(ActionColour.Camera), QuickLocale.CameraOpen,
            () => QuickActions.ToggleCamera());
        _photos = QuickTile.Stacked(dash, tiles[1], "image", ActionColour.Of(ActionColour.PictureSave), QuickLocale.Photos,
            () => QuickActions.Photos(Dash));

        _hint = SettingsUI.Label(root, "Hint", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(0f, -(HintTop + HintLine * 2f)), new float2(0f, -HintTop));
        _hint.WordWrap.Value = true;
        _hint.Ellipsis.Value = false;
        _hint.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _hint.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_hint, QuickLocale.CameraHint);
        _heading = Heading(root, dash, "PhotosHeading", 0f, "Settings.Interface.Section.Photos".AsLocale("Photos"));

        Row(root, dash, "HandFrame", "Settings.Photos.HandFrame".AsLocale("Hand Viewfinder"),
            "Settings.Photos.HandFrame.Hint".AsLocale("In VR, an L with your left hand, index finger up, opens a viewfinder. The right trigger takes the photo"),
            () => EngineSettings.HandFrame, v => EngineSettings.HandFrame = v);
        Row(root, dash, "ToInventory", "Settings.Photos.ToInventory".AsLocale("Save Photos to Inventory"),
            "Settings.Photos.ToInventory.Hint".AsLocale("Every photo also goes into the Photos folder of your inventory"),
            () => EngineSettings.PhotosToInventory, v => EngineSettings.PhotosToInventory = v);
        Row(root, dash, "ShowCapture", "Settings.Photos.ShowCapture".AsLocale("Show When I'm Recording"),
            "Settings.Photos.ShowCapture.Hint".AsLocale("Others see REC or LIVE over your name while OBS records or streams"),
            () => EngineSettings.ShowCapture, v => EngineSettings.ShowCapture = v);
        Lay();
    }

    private void Row(Slot root, Dashboard dash, string name, in LocaleText label, in LocaleText hint, Func<bool> read, Action<bool> write)
        => _rows.Add(QuickSwitchRow.Build(dash, Band(root, name, 0f, 50f), label, hint, read, write));

    private void Lay()
    {
        var font = Dash?.Font.Target;
        float width = BodyWidth;
        string now = LocaleManager.CurrentLocale + width + (font?.Asset is { IsValid: true });
        if (_laidFor == now || _hint == null || _heading == null)
            return;
        _laidFor = now;
        float top = HintTop + Fit.MeasureLines(font, _hint.Content.Value, DashTheme.FontSmall, width) * HintLine;
        SettingsUI.SetOffsets(SettingsUI.Rect(_hint.Slot), new float2(0f, -top), new float2(0f, -HintTop));
        top += 10f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_heading.Slot), new float2(0f, -(top + 18f)), new float2(0f, -top));
        top += 24f;
        foreach (var row in _rows)
        {
            float tall = row.HeightFor(width);
            SettingsUI.SetOffsets(SettingsUI.Rect(row.Slot), new float2(0f, -(top + tall)), new float2(0f, -top));
            top += tall + RowGap;
        }
        _height = top - RowGap;
    }

    protected override void Poll()
    {
        if (_camera == null)
            return;
        Lay();
        _camera.SetText((QuickActions.CameraShown ? QuickLocale.CameraAway
            : QuickActions.CameraActive ? QuickLocale.CameraShow : QuickLocale.CameraOpen).Resolve());
        _camera.SetLit(QuickActions.CameraActive);
        _camera.SetAvailable(QuickActions.CameraUnavailable);
        _photos?.SetAvailable(InventorySync.SignedIn ? null : QuickLocale.SignedOut.Resolve());
        foreach (var row in _rows)
            row.Refresh();
    }
}
