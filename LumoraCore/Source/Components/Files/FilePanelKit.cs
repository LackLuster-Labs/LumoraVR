// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Files;

// the parts the file panels are built from. positions count down from the top left
internal static class FilePanelKit
{
    public const float Pad = 18f;
    public const float FieldHeight = 40f;
    public const float ButtonHeight = 44f;

    private static readonly LocaleText ChipStandard = "Files.SavePanel.Lumora".AsLocale("Documents/Lumora");
    private static readonly LocaleText ChipDocuments = "Files.SavePanel.Documents".AsLocale("Documents");
    private static readonly LocaleText ChipDesktop = "Files.SavePanel.Desktop".AsLocale("Desktop");
    private static readonly LocaleText ChipDownloads = "Files.SavePanel.Downloads".AsLocale("Downloads");

    public static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    public static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    public static Text Label(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint, float x, float top, float width, float height)
        => SettingsUI.Label(parent, name, font, size, tint, TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    public static Text Lines(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint, float x, float top, float width, float height)
    {
        var text = Label(parent, name, font, size, tint, x, top, width, height);
        text.WordWrap.Value = true;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    public static Slot BottomRow(Slot parent, string name, float width)
        => SettingsUI.Child(parent, name, float2.Zero, float2.Zero, new float2(Pad, Pad - 6f), new float2(Pad + width, Pad - 6f + ButtonHeight));

    // replacing throws the old file away, so it gets the red of the destroy buttons
    public static Button Bottom(Slot row, IAssetProvider<FontSet>? font, LocaleText label, float x, float width, bool primary, Action onClick, bool danger = false)
    {
        var slot = SettingsUI.Child(row, label.Fallback ?? "Button", float2.Zero, new float2(0f, 1f), new float2(x, 0f), new float2(x + width, 0f));
        var fill = primary ? DashTheme.Accent : danger ? DashTheme.Negative.WithAlpha(0.14f) : DashTheme.Surface;
        var plate = SettingsUI.Panel(slot, fill, danger ? DashTheme.Negative.WithAlpha(0.45f) : DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => onClick();
        var driver = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
        driver.HoverColor.Value = primary ? DashTheme.AccentHover : danger ? DashTheme.Negative.WithAlpha(0.24f) : DashTheme.SurfaceHover;
        driver.PushedColor.Value = primary ? DashTheme.AccentPressed : danger ? DashTheme.Negative.WithAlpha(0.32f) : DashTheme.SurfacePressed;
        var ink = primary ? DashTheme.OnAccent : danger ? DashTheme.NegativeHover : DashTheme.Text;
        var text = SettingsUI.FillLabel(slot, "Label", font, DashTheme.FontSmall, ink, TextHorizontalAlignment.Center, shrinkToFit: true);
        text.Content.Value = label.Resolve();
        return button;
    }

    // the usual places to put a file, each fills the folder field
    public static void FolderChips(Slot row, IAssetProvider<FontSet>? font, Action<string> chosen)
    {
        float x = 0f;
        Chip(row, font, ChipStandard, 150f, ref x, StoredFiles.StandardFolder, chosen);
        Chip(row, font, ChipDocuments, 110f, ref x, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), chosen);
        Chip(row, font, ChipDesktop, 96f, ref x, Environment.GetFolderPath(Environment.SpecialFolder.Desktop), chosen);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Chip(row, font, ChipDownloads, 110f, ref x, string.IsNullOrEmpty(home) ? string.Empty : Path.Combine(home, "Downloads"), chosen);
    }

    private static void Chip(Slot row, IAssetProvider<FontSet>? font, LocaleText label, float width, ref float x, string folder, Action<string> chosen)
    {
        if (string.IsNullOrEmpty(folder))
            return;
        var slot = SettingsUI.Child(row, label.Fallback ?? "Chip", new float2(0f, 0f), new float2(0f, 1f), new float2(x, 0f), new float2(x + width, 0f));
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusChip);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => chosen(folder);
        var driver = button.AddStateTint(plate.Color, DashTheme.Surface, TintBlend.Replace);
        driver.HoverColor.Value = DashTheme.SurfaceHover;
        driver.PushedColor.Value = DashTheme.SurfacePressed;
        var text = SettingsUI.FillLabel(slot, "Label", font, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Center, shrinkToFit: true);
        text.Content.Value = label.Resolve();
        x += width + 6f;
    }

    public static void Icon(Slot tile, string name, float size, in color tint)
    {
        var middle = new float2(0.5f, 0.5f);
        var mark = SettingsUI.Child(tile, "Icon", middle, middle, new float2(-size * 0.5f, -size * 0.5f), new float2(size * 0.5f, size * 0.5f));
        var picture = mark.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new Uri($"res://Assets/Textures/Icons/{name}.svg");
        var image = mark.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = tint;
    }

    public static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    public static async Task<string> FreeName(string folder, string name)
    {
        var free = await BlockingCall.Run(PathInput.RootOf(folder), FileSources.AnswerTimeout, () =>
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            for (int i = 2; i < 10000; i++)
            {
                string candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
                if (!File.Exists(candidate))
                    return candidate;
            }
            return Path.Combine(folder, $"{stem} ({Guid.NewGuid():N}){ext}");
        });
        return free.Value ?? Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({Guid.NewGuid():N}){Path.GetExtension(name)}");
    }
}
