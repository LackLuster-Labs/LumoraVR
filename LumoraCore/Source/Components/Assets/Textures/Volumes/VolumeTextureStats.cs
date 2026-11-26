// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Localization;

namespace Lumora.Core.Assets;

internal static class VolumeTextureStats
{
    public static void Build(UIBuilder ui, VolumeTextureAsset? asset, LocaleText missing)
    {
        var size = "Inspector.VolumeTexture.Size".AsLocale("Size");
        var texels = asset?.Texels;
        if (asset == null || texels == null)
        {
            InspectorStats.AddRow(ui, size, missing);
            return;
        }
        InspectorStats.AddRow(ui, size, $"{texels.Width} x {texels.Height} x {texels.Depth}");
        bool half = texels.Format == Math.VolumeTexelFormat.RgbaHalf;
        InspectorStats.AddRow(ui, "Inspector.VolumeTexture.Format".AsLocale("Format"), asset.SRgb
            ? half ? "Inspector.VolumeTexture.HalfSrgb".AsLocale("RGBA half float, sRGB") : "Inspector.VolumeTexture.BytesSrgb".AsLocale("RGBA 8-bit, sRGB")
            : half ? "Inspector.VolumeTexture.Half".AsLocale("RGBA half float") : "Inspector.VolumeTexture.Bytes".AsLocale("RGBA 8-bit"));
        InspectorStats.AddRow(ui, "Inspector.VolumeTexture.Mips".AsLocale("Mips"), texels.Levels.ToString());
        InspectorStats.AddRow(ui, "Inspector.VolumeTexture.Memory".AsLocale("Memory"), InspectorStats.Bytes(texels.ByteSize));
        if (asset.FileBytes > 0)
            InspectorStats.AddRow(ui, "Inspector.VolumeTexture.File".AsLocale("File"), InspectorStats.Bytes(asset.FileBytes));
        InspectorStats.AddRow(ui, "VRAM", asset.GpuBytes is { } vram
            ? InspectorStats.Bytes(vram)
            : "Inspector.VolumeTexture.NoReport".AsLocale("renderer has not reported yet"));
    }
}
