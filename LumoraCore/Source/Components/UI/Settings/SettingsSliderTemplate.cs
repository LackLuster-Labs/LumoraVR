// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed record SliderSideButton(LocaleText Label, Func<bool> Shown, Action Press);

internal sealed class SettingsSliderTemplate : SettingsRowTemplate
{
    private const float Knob = 8f;
    private const float ValueSize = 13f;
    private const float ValueMost = 132f;

    public SettingsSliderTemplate(SettingsFonts fonts) : base(fonts) { }

    public SliderSideButton? Side { get; init; }

    protected override float ControlHeight(ListingItem item) => SettingsMetrics.SliderBand;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);

        var value = SettingsUI.Label(shell.Control, "Value", Fonts.Medium, ValueSize, BigPaint.RowWord,
            TextHorizontalAlignment.Right, new float2(1f, 0f), new float2(1f, 1f),
            new float2(-SettingsMetrics.ValueWidth, 0f), float2.Zero, shrinkToFit: true);
        var host = SettingsUI.Band(shell.Control, "Bar", SettingsMetrics.SliderBand,
            0f, SettingsMetrics.ValueWidth + SettingsMetrics.ValueGap);

        builder.PushStyle();
        builder.ForegroundColor(DashTheme.Accent);
        builder.DescendInto(host);
        var slider = builder.Slider(0f, 0f, 1f, null, DashTheme.SurfaceHover);
        builder.Ascend();
        builder.PopStyle();

        // Slider() sizes itself for a horizontal layout cell, this row anchors, so pin it
        var rect = SettingsUI.Rect(slider.Slot);
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;

        var track = slider.Slot.FindChild("Track", recursive: false)?.GetComponent<Image>();
        var fill = track?.Slot.FindChild("Fill", recursive: false)?.GetComponent<Image>();
        if (track != null)
            track.CornerRadius.Value = 3f;
        if (fill != null)
            fill.CornerRadius.Value = 3f;
        var handle = slider.Slot.FindChild("HandleArea", recursive: false)
            ?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>();
        // the builder paints the handle the same accent as the fill so it vanishes on a filled track, genius
        // reconfigure the existing tint driver, a second one stacked behind it does fuck all - xlinka
        if (handle != null)
        {
            handle.OuterRadius.Value = Knob;
            handle.OutlineThickness.Value = 0f;
            slider.AddStateTint(handle.Tint, DashTheme.Text);
        }

        var listingRow = new SliderRow { Shell = shell, Bar = slider, Value = value, Fill = fill, BarHost = SettingsUI.Rect(host) };
        if (Side != null)
        {
            var right = new float2(1f, 0.5f);
            var sideHost = SettingsUI.Child(shell.Control, "Side", right, right, float2.Zero, float2.Zero);
            var chip = SettingsChip.Build(sideHost, Fonts.Medium, SettingsMetrics.StripSize, DashTheme.RadiusControl);
            chip.Button.Clicked += (_, _) => Side.Press();
            sideHost.ActiveSelf.Value = false;
            listingRow.Side = Side;
            listingRow.SideChip = chip;
        }
        slider.ValueChanged += (_, raw) =>
        {
            if (listingRow.Item is not ListingSlider item || !item.Interactable)
                return;
            float snapped = item.Snap(raw);
            item.Write(snapped);
            float applied = item.Read();
            listingRow.ShowValue(item, applied);
            // the write can clamp or bucket, put the handle where the setting landed, not where the pointer let go
            if (applied != raw)
            {
                slider.Value.Value = applied;
                slider.UpdateHandleDrives();
            }
        };
        return listingRow;
    }

    private sealed class SliderRow : ListingRow
    {
        // the track stands this far inside its slot so the handle has room at both ends
        private const float HandleRoom = 9f;
        private const float SidePad = 22f;

        public required SettingsRowShell Shell;
        public required Slider Bar;
        public required Text Value;
        public required RectTransform BarHost;
        public Image? Fill;
        public SliderSideButton? Side;
        public SettingsChip? SideChip;

        private ListingItem? _shownFor;
        private float _shown;
        private int _shownUnits;
        private string _shownLocale = string.Empty;
        private int _shownMeasures;
        private float _valueWidth = -1f;
        private float _sideWidth;

        public void ShowValue(ListingSlider item, float value)
        {
            _shownFor = item;
            _shown = value;
            string words = item.Describe(value);
            ListingStyle.SetText(Value, words);
            LayBar(MathF.Max(_valueWidth, WidthOf(words)), _sideWidth);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (item is not ListingSlider slider)
            {
                ListingStyle.SetText(Value, item.Detail);
                return;
            }

            float current = slider.Read();
            ListingStyle.SetSlider(Bar, slider.Min, slider.Max, current);
            ListingStyle.SetInteractable(Bar, item.Interactable);
            ListingStyle.SetTextColor(Value, item.Interactable ? BigPaint.RowWord : DashTheme.TextMuted);
            if (Fill != null)
                SettingsUI.SetTint(Fill, item.Interactable ? DashTheme.Accent : DashTheme.TextMuted);

            float side = SideWidth();
            // skip formatting unmoved values. keyed on the item too, a recycled row can land on the same number
            // and on the units, which rewrite a lengths text without moving its value -xlinka
            if (ReferenceEquals(_shownFor, item) && _shown == current && _shownUnits == EngineSettings.UnitsVersion
                && _shownLocale == LocaleManager.CurrentLocale && _shownMeasures == Shell.Fit.Measures && side == _sideWidth)
                return;
            // the number keeps the room its longest words need, so the track stands still while it is dragged
            bool moved = !ReferenceEquals(_shownFor, item) || _shownUnits != EngineSettings.UnitsVersion || _shownLocale != LocaleManager.CurrentLocale
                || _shownMeasures != Shell.Fit.Measures;
            _shownUnits = EngineSettings.UnitsVersion;
            _shownLocale = LocaleManager.CurrentLocale;
            _shownMeasures = Shell.Fit.Measures;
            _sideWidth = side;
            if (moved)
                _valueWidth = MathF.Max(SettingsMetrics.ValueWidth, MathF.Max(WidthOf(slider.Describe(slider.Min)), WidthOf(slider.Describe(slider.Max))));
            ShowValue(slider, current);
        }

        public override void Unbind()
        {
            _shownFor = null;
            Shell.Unbind();
        }

        private float WidthOf(string words) => MathF.Min(ValueMost, Shell.Fit.MeasureWidth(Value.Font.Target, words, ValueSize) + 2f);

        private float SideWidth()
        {
            if (Side == null || SideChip == null)
                return 0f;
            bool shown = Side.Shown();
            ListingStyle.SetActive(SideChip.Slot, shown);
            if (!shown)
                return 0f;
            string words = Side.Label.Resolve();
            ListingStyle.SetText(SideChip.Text, words);
            SideChip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, BigPaint.CardRim, DashTheme.Text);
            float width = Shell.Fit.MeasureWidth(SideChip.Text.Font.Target, words, SettingsMetrics.StripSize) + SidePad;
            float half = SettingsMetrics.ControlBand * 0.5f;
            SettingsUI.SetOffsets(SettingsUI.Rect(SideChip.Slot), new float2(-width, -half), new float2(0f, half));
            return width;
        }

        private void LayBar(float value, float side)
        {
            _valueWidth = value;
            float room = side > 0f ? side + SettingsMetrics.ValueGap : 0f;
            SettingsUI.SetOffsets(SettingsUI.Rect(Value.Slot), new float2(-(value + room), 0f), new float2(-room, 0f));
            float half = SettingsMetrics.SliderBand * 0.5f;
            SettingsUI.SetOffsets(BarHost, new float2(-HandleRoom, -half), new float2(-(value + SettingsMetrics.ValueGap + room) + HandleRoom, half));
        }
    }
}
