// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed class VideoImportDialog : ImportDialog
{
    public readonly Sync<VideoProjection> Projection;
    public readonly Sync<StereoLayout> Layout;

    protected override LocaleText TitleText => ImportLocale.VideoTitle;

    public VideoImportDialog()
    {
        Projection = new Sync<VideoProjection>(this, VideoProjection.Flat);
        Layout = new Sync<StereoLayout>(this, StereoLayout.None);
    }

    protected override void OpenRoot(UIBuilder ui)
    {
        var body = SetupSection(ui, ImportLocale.VideoQuestion, backButton: false);
        SetupGrid(body);
        GridButton(body, ImportLocale.Regular, PresetRegular);
        GridButton(body, "360", Preset360);
        GridButton(body, "180", Preset180);
        GridButton(body, ImportLocale.VideoStereo, PresetStereoFlat);
        GridButton(body, ImportLocale.VideoStereo360, PresetStereo360);
        GridButton(body, ImportLocale.VideoStereo180, PresetStereo180);
        GridButton(body, ImportLocale.AsRaw, AsRawFile, BackColor);
    }

    public void PresetRegular()
    {
        Projection.Value = VideoProjection.Flat;
        Layout.Value = StereoLayout.None;
        RunImport();
    }

    public void Preset360()
    {
        Projection.Value = VideoProjection.Sphere360;
        Layout.Value = StereoLayout.None;
        RunImport();
    }

    public void Preset180()
    {
        Projection.Value = VideoProjection.Sphere180;
        Layout.Value = StereoLayout.None;
        RunImport();
    }

    public void PresetStereoFlat()
    {
        Projection.Value = VideoProjection.Flat;
        OpenPage(MenuStereoLayout);
    }

    public void PresetStereo360()
    {
        Projection.Value = VideoProjection.Sphere360;
        OpenPage(MenuStereoLayout);
    }

    public void PresetStereo180()
    {
        Projection.Value = VideoProjection.Sphere180;
        OpenPage(MenuStereoLayout);
    }

    private void MenuStereoLayout(UIBuilder ui)
    {
        var body = SetupSection(ui, ImportLocale.VideoLeftEye);
        SetupGrid(body);
        GridButton(body, ImportLocale.VideoHorizontalLR, PickHorizontalLR);
        GridButton(body, ImportLocale.VideoHorizontalRL, PickHorizontalRL);
        GridButton(body, ImportLocale.VideoVerticalLR, PickVerticalLR);
        GridButton(body, ImportLocale.VideoVerticalRL, PickVerticalRL);
    }

    public void PickHorizontalLR() => PickLayout(StereoLayout.Horizontal_LR);
    public void PickHorizontalRL() => PickLayout(StereoLayout.Horizontal_RL);
    public void PickVerticalLR() => PickLayout(StereoLayout.Vertical_LR);
    public void PickVerticalRL() => PickLayout(StereoLayout.Vertical_RL);

    private void PickLayout(StereoLayout layout)
    {
        Layout.Value = layout;
        RunImport();
    }

    public void RunImport()
    {
        if (!CanInteract || RefuseSpawn()) return;

        var handler = ImportHandlers.Video;
        if (handler == null)
        {
            Logger.Warn($"VideoImportDialog: no video pipeline - {Paths.Count} source(s) not imported.");
            ShowUnsupported(ImportLocale.VideoNoPlayback);
            return;
        }

        Logger.Debug($"VideoImportDialog: importing {Paths.Count} source(s) as {Projection.Value}/{Layout.Value}");

        int rowSize = (int)MathF.Max(1f, MathF.Ceiling(MathF.Sqrt(Paths.Count)));
        int index = 0;
        var basePos = Slot.GlobalPosition;
        var baseRot = Slot.GlobalRotation;
        var target = ResolveTargetWorld();

        foreach (var source in Paths)
        {
            var s = target.AddSpawnSlot(target.RootSlot, NameFor(source));
            var offset = UniversalImporter.GridOffset(ref index, rowSize);
            s.GlobalPosition = basePos + baseRot * offset;
            s.GlobalRotation = baseRot;
            s.GlobalScale = float3.One;

            var options = new VideoImportOptions(IsRemote(source), Layout.Value, Projection.Value);
            var captured = source;
            FavouriteSpawn.Fill<Media.VideoPlayer>(s, FavouriteKind.VideoPlayer, favourite =>
            {
                if (!s.IsDestroyed)
                    _ = handler.ImportAsync(s, captured, options);
            });
        }

        Slot.Destroy();
    }

    // local:// resolves to a file on this machine not a stream, even though it parses as a bloody URI
    private static bool IsRemote(string source)
        => Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && !uri.IsFile
            && !string.Equals(uri.Scheme, "local", StringComparison.OrdinalIgnoreCase);

    private static string NameFor(string source)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            var last = Path.GetFileName(uri.AbsolutePath);
            return string.IsNullOrEmpty(last) ? uri.Host : last;
        }
        var name = Path.GetFileName(source);
        return string.IsNullOrEmpty(name) ? source : name;
    }
}
