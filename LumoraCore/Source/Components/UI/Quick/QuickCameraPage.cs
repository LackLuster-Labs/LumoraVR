// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickCameraPage : QuickPage
{
    private const float TilesHeight = 96f;
    private const float HeadingTop = 112f;
    private const float RowsTop = 140f;
    private const float RowGap = 8f;

    private QuickTile? _camera;
    private QuickTile? _photos;
    private readonly List<QuickSwitchRow> _rows = new();

    public override LocaleText Title => QuickLocale.TabCamera;

    internal QuickTile? CameraTile => _camera;
    internal QuickTile? PhotosTile => _photos;
    internal IReadOnlyList<QuickSwitchRow> Rows => _rows;

    protected override void Build(Slot root, Dashboard dash)
    {
        var band = Band(root, "Tiles", 0f, TilesHeight);
        var cameraHost = SettingsUI.Child(band, "Camera", float2.Zero, new float2(0.62f, 1f), float2.Zero, new float2(-6f, 0f));
        cameraHost.AttachComponent<DrawBatchRoot>();
        _camera = QuickTile.Inline(dash, cameraHost, "camera", ActionColour.Of(ActionColour.Camera), QuickLocale.CameraOpen,
            () => QuickActions.ToggleCamera());
        _camera.SetNote(QuickLocale.CameraHint.Resolve());
        var photosHost = SettingsUI.Child(band, "Photos", new float2(0.62f, 0f), float2.One, new float2(6f, 0f), float2.Zero);
        photosHost.AttachComponent<DrawBatchRoot>();
        _photos = QuickTile.Inline(dash, photosHost, "image", ActionColour.Of(ActionColour.PictureSave), QuickLocale.Photos,
            () => QuickActions.Photos(Dash));

        Heading(root, dash, "PhotosHeading", HeadingTop, "Settings.Interface.Section.Photos".AsLocale("Photos"));
        float top = RowsTop;
        Row(root, dash, ref top, "HandFrame", "Settings.Photos.HandFrame".AsLocale("Hand Viewfinder"),
            "Settings.Photos.HandFrame.Hint".AsLocale("An L with the left hand, index up, opens a viewfinder; the right trigger takes the photo"),
            () => EngineSettings.HandFrame, v => EngineSettings.HandFrame = v);
        Row(root, dash, ref top, "ToInventory", "Settings.Photos.ToInventory".AsLocale("Save Photos to Inventory"),
            "Settings.Photos.ToInventory.Hint".AsLocale("Every photo also goes into the Photos folder of your inventory"),
            () => EngineSettings.PhotosToInventory, v => EngineSettings.PhotosToInventory = v);
        Row(root, dash, ref top, "ShowCapture", "Settings.Photos.ShowCapture".AsLocale("Show When I'm Recording"),
            "Settings.Photos.ShowCapture.Hint".AsLocale("Others see REC or LIVE over your name while OBS records or streams"),
            () => EngineSettings.ShowCapture, v => EngineSettings.ShowCapture = v);
    }

    private void Row(Slot root, Dashboard dash, ref float top, string name, in LocaleText label, in LocaleText hint,
        System.Func<bool> read, System.Action<bool> write)
    {
        _rows.Add(QuickSwitchRow.Build(dash, Band(root, name, top, QuickSwitchRow.Height), label, hint, read, write));
        top += QuickSwitchRow.Height + RowGap;
    }

    protected override void Poll()
    {
        if (_camera == null)
            return;
        _camera.SetText((QuickActions.CameraShown ? QuickLocale.CameraAway
            : QuickActions.CameraActive ? QuickLocale.CameraShow : QuickLocale.CameraOpen).Resolve());
        _camera.SetLit(QuickActions.CameraActive);
        _camera.SetAvailable(QuickActions.CameraUnavailable);
        _photos?.SetAvailable(InventorySync.SignedIn ? null : QuickLocale.SignedOut.Resolve());
        foreach (var row in _rows)
            row.Refresh();
    }
}
