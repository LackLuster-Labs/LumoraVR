// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class FacePreviewTemplate : ListingRowTemplate
{
    private const float ButtonHeight = 32f;
    private const float Inset = 18f;
    private const float Arrow = 11f;
    private const float WordSize = 13f;

    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;
    private bool _open;

    public FacePreviewTemplate(SettingsFonts fonts, SettingsRowFit fit, Func<string, IAssetProvider<TextureAsset>?> icons)
    {
        _fonts = fonts;
        _fit = fit;
        _icons = icons;
    }

    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }
    public override float HeightFor(ListingItem item) => EyeTrackingPreview.HeightFor(_fit.Width, _open, EyeTrackingPreview.MouthThere);

    private static string Word => "Settings.Devices.Face.Numbers".AsLocale("Numbers").Resolve();

    private float ButtonWidth => 12f + Arrow + 8f + MathF.Max(40f, _fit.MeasureWidth(_fonts.Medium, Word, WordSize)) + 13f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Panel(row, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
        float width = ButtonWidth;
        var preview = row.AttachComponent<EyeTrackingPreview>();
        preview.Build(_fonts, _fit, Inset + width + 12f);
        var corner = float2.One;
        float top = EyeTrackingPreview.Middle - ButtonHeight * 0.5f;
        var host = SettingsUI.Child(row, "Numbers button", corner, corner, new float2(-(Inset + width), -(top + ButtonHeight)), new float2(-Inset, -top));
        host.AttachComponent<DrawBatchRoot>();
        var chip = SettingsChip.Build(host, _fonts.Medium, WordSize, SettingsMetrics.ControlRadius);
        chip.Text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        SettingsUI.SetOffsets(SettingsUI.Rect(chip.Text.Slot), new float2(12f + Arrow + 8f, 0f), new float2(-6f, 0f));
        var arrow = SettingsUI.Child(host, "Arrow", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(12f, -Arrow * 0.5f), new float2(12f + Arrow, Arrow * 0.5f)).AttachComponent<Image>();
        arrow.PreserveAspect.Value = true;
        arrow.HitTarget.Value = false;
        arrow.Tint.Value = DashTheme.TextDim;
        chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, BigPaint.CardRim, DashTheme.Text);
        var made = new PreviewRow { Template = this, Preview = preview, Chip = chip, Arrow = arrow };
        chip.Button.Clicked += (_, _) =>
        {
            _open = !_open;
            view.HoldPlace();
            view.Refresh();
        };
        return made;
    }

    private sealed class PreviewRow : ListingRow
    {
        public required FacePreviewTemplate Template;
        public required EyeTrackingPreview Preview;
        public required SettingsChip Chip;
        public required Image Arrow;

        private bool? _open;
        private bool _mouth;

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Chip.Text, Word);
            bool mouth = EyeTrackingPreview.MouthThere;
            if (_open == Template._open && _mouth == mouth)
                return;
            if (_open != null && _mouth != mouth && Template._open)
                Template._fit.MarkStale();
            _open = Template._open;
            _mouth = mouth;
            Preview.Show(Template._open);
            var icon = Template._icons(Template._open ? "chevron-down" : "forward");
            if (icon != null && !ReferenceEquals(Arrow.Texture.Target, icon))
                Arrow.Texture.Target = icon;
        }
    }
}
