// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed record SliderSideButton(LocaleText Label, Func<bool> Shown, Action Press);

internal sealed class SettingsSliderTemplate : SettingsRowTemplate
{
    private const float Knob = 8f;
    private const float ValueSize = 13f;
    private const float ValueMost = 132f;
    // words sit this far in from either side of the number's box - xlinka
    private const float BoxPad = 9f;
    // a box is this much wider than the plain number's column - xlinka
    private const float BoxRoom = 12f;
    private const float MuteWidth = 32f;
    private const float MuteIcon = 16f;

    public SettingsSliderTemplate(SettingsFonts fonts) : base(fonts) { }

    public SliderSideButton? Side { get; init; }

    // a speaker button after the number, the row's item carries a SliderMute in its Tag - xlinka
    public bool Mutes { get; init; }

    public Func<string, IAssetProvider<TextureAsset>?>? Icons { get; init; }

    protected override float ControlHeight(ListingItem item) => SettingsMetrics.SliderBand;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);

        var right = new float2(1f, 0.5f);
        float half = SettingsMetrics.ControlBand * 0.5f;
        var box = SettingsUI.Child(shell.Control, "Value", right, right, new float2(-SettingsMetrics.ValueWidth, -half), new float2(0f, half));
        var input = DashTextField.Attach(box, Fonts.Medium, ValueSize, string.Empty, 16, BigPaint.CardRim);
        box.GetComponent<RoundedPanel>()!.CornerRadius.Value = SettingsMetrics.ControlRadius;
        var value = box.FindChild("Text", recursive: false)!.GetComponent<Text>()!;
        value.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
        SettingsUI.SetOffsets(SettingsUI.Rect(value.Slot), new float2(BoxPad, 0f), new float2(-BoxPad, 0f));
        // blur commits like Enter, Escape still drops it - xlinka
        input.SubmitOnBlur.Value = true;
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

        var listingRow = new SliderRow { Shell = shell, Bar = slider, Value = value, Input = input, Box = SettingsUI.Rect(box), Plate = box.GetComponent<RoundedPanel>()!, Fill = fill, BarHost = SettingsUI.Rect(host) };
        if (Side != null)
        {
            var sideHost = SettingsUI.Child(shell.Control, "Side", right, right, float2.Zero, float2.Zero);
            var chip = SettingsChip.Build(sideHost, Fonts.Medium, SettingsMetrics.StripSize, DashTheme.RadiusControl);
            chip.Button.Clicked += (_, _) => Side.Press();
            sideHost.ActiveSelf.Value = false;
            listingRow.Side = Side;
            listingRow.SideChip = chip;
        }
        if (Mutes)
        {
            var muteHost = SettingsUI.Child(shell.Control, "Mute", right, right, new float2(-MuteWidth, -half), new float2(0f, half));
            // Panel before Button, see SettingsChip - xlinka
            var plate = SettingsUI.Panel(muteHost, DashTheme.Surface, BigPaint.CardRim, SettingsMetrics.ControlRadius);
            var press = muteHost.AttachComponent<Button>();
            var mid = new float2(0.5f, 0.5f);
            var glyph = SettingsUI.Child(muteHost, "Glyph", mid, mid, new float2(-MuteIcon * 0.5f, -MuteIcon * 0.5f), new float2(MuteIcon * 0.5f, MuteIcon * 0.5f)).AttachComponent<Image>();
            glyph.PreserveAspect.Value = true;
            glyph.HitTarget.Value = false;
            listingRow.Mute = new MuteButton { Plate = plate, Press = press, Glyph = glyph, Loud = Icons?.Invoke("volume"), Quiet = Icons?.Invoke("volume-off") };
            press.HoverEntered += _ => listingRow.HoverMute(true);
            press.HoverExited += _ => listingRow.HoverMute(false);
            press.Clicked += (_, _) =>
            {
                if (listingRow.Item is not ListingSlider { Interactable: true, Tag: SliderMute mute } item)
                    return;
                mute.Write(!mute.Read());
                listingRow.Bind(item);
            };
        }
        slider.ValueChanged += (_, raw) =>
        {
            if (listingRow.Item is not ListingSlider item || !item.Interactable)
                return;
            float snapped = item.Snap(raw);
            if (item.ApplyOnRelease)
            {
                // drag only previews the value; the setting is written once the pointer lets go
                listingRow.Preview(item, snapped);
                return;
            }
            item.Write(snapped);
            // moving a muted one means you want to hear it - xlinka
            if (item.Tag is SliderMute { } mute && mute.Read())
                mute.Write(false);
            float applied = item.Read();
            listingRow.ShowValue(item, applied);
            // the write can clamp or bucket, put the handle where the setting landed, not where the pointer let go
            if (applied != raw)
            {
                slider.Value.Value = System.Math.Clamp(applied, item.Min, item.Max);
                slider.UpdateHandleDrives();
            }
        };
        slider.Released += _ =>
        {
            if (listingRow.Item is ListingSlider { ApplyOnRelease: true, Interactable: true } item)
                listingRow.CommitPending(item);
        };
        input.EditingStarted += _ => listingRow.StartEdit();
        input.EditingFinished += (_, text) => listingRow.Commit(text);
        input.FocusLost += (_, _) => listingRow.EndEdit();
        return listingRow;
    }

    private sealed class MuteButton
    {
        public required RoundedPanel Plate;
        public required Button Press;
        public required Image Glyph;
        public IAssetProvider<TextureAsset>? Loud;
        public IAssetProvider<TextureAsset>? Quiet;
        public bool Hovered;
        public bool Muted;
    }

    private sealed class SliderRow : ListingRow
    {
        // the track stands this far inside its slot so the handle has room at both ends
        private const float HandleRoom = 9f;
        private const float SidePad = 22f;

        public required SettingsRowShell Shell;
        public required Slider Bar;
        public required Text Value;
        public required TextInput Input;
        public required RectTransform Box;
        public required RoundedPanel Plate;
        private bool _typing = true;
        private bool _shownTyping = true;
        public required RectTransform BarHost;
        public Image? Fill;
        public SliderSideButton? Side;
        public SettingsChip? SideChip;
        public MuteButton? Mute;

        private ListingItem? _shownFor;
        private float _shown;
        private int _shownUnits;
        private string _shownLocale = string.Empty;
        private int _shownMeasures;
        private float _valueWidth = -1f;
        private float _sideWidth;
        private bool _shownMuted;
        // rows are pooled, an edit belongs to the item it started on - xlinka
        private string? _editing;
        // dragged value of an ApplyOnRelease slider, kept through value refreshes until release
        private ListingSlider? _pendingFor;
        private float _pending;

        public void Preview(ListingSlider item, float value)
        {
            _pendingFor = item;
            _pending = value;
            ShowValue(item, value);
            float shown = System.Math.Clamp(value, item.Min, item.Max);
            if (Bar.Value.Value != shown)
            {
                Bar.Value.Value = shown;
                Bar.UpdateHandleDrives();
            }
        }

        public void CommitPending(ListingSlider item)
        {
            if (!ReferenceEquals(_pendingFor, item))
                return;
            float value = _pending;
            _pendingFor = null;
            item.Write(value);
            if (item.Tag is SliderMute { } mute && mute.Read())
                mute.Write(false);
            float applied = item.Read();
            ShowValue(item, applied);
            float shown = System.Math.Clamp(applied, item.Min, item.Max);
            if (Bar.Value.Value != shown)
            {
                Bar.Value.Value = shown;
                Bar.UpdateHandleDrives();
            }
        }

        public void ShowValue(ListingSlider item, float value)
        {
            _shownFor = item;
            _shown = value;
            string words = item.Describe(value);
            // the field owns its words, writing the label under it gets undone on its next update - xlinka
            if (!Input.IsFocused && !string.Equals(Input.Text.Value, words, StringComparison.Ordinal))
                Input.Text.Value = words;
            Ink(item);
            LayBar(MathF.Max(_valueWidth, WidthOf(words)), _sideWidth);
        }

        private bool Muted(ListingItem item) => item.Tag is SliderMute mute && mute.Read();

        private void Ink(ListingSlider item)
        {
            bool quiet = !item.Interactable || Muted(item);
            if (!_typing)
                SettingsUI.SetPaint(Plate, color.Transparent, color.Transparent);
            if (!Input.IsFocused)
                ListingStyle.SetTextColor(Value, quiet ? DashTheme.TextMuted : _typing ? DashTheme.Text : BigPaint.RowWord);
            if (Fill != null)
                SettingsUI.SetTint(Fill, quiet ? DashTheme.TextMuted : DashTheme.Accent);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (item is not ListingSlider slider)
            {
                _pendingFor = null;
                Input.Text.Value = item.Detail ?? string.Empty;
                return;
            }

            bool pending = ReferenceEquals(_pendingFor, slider);
            if (!pending)
                _pendingFor = null;
            float current = pending ? _pending : slider.Read();
            ListingStyle.SetSlider(Bar, slider.Min, slider.Max, System.Math.Clamp(current, slider.Min, slider.Max));
            ListingStyle.SetInteractable(Bar, item.Interactable);
            _typing = Scale(slider) != null;
            float pad = _typing ? BoxPad : 0f;
            SettingsUI.SetOffsets(SettingsUI.Rect(Value.Slot), new float2(pad, 0f), new float2(-pad, 0f));
            bool locked = !item.Interactable || !_typing;
            if (Input.ReadOnly.Value != locked)
                Input.ReadOnly.Value = locked;

            float side = SideWidth(slider);
            bool muted = Muted(item);
            Ink(slider);
            // skip formatting unmoved values. keyed on the item too, a recycled row can land on the same number
            // and on the units, which rewrite a lengths text without moving its value -xlinka
            if (ReferenceEquals(_shownFor, item) && _shown == current && _shownUnits == EngineSettings.UnitsVersion
                && _shownLocale == LocaleManager.CurrentLocale && _shownMeasures == Shell.Fit.Measures && side == _sideWidth && muted == _shownMuted
                && _typing == _shownTyping)
                return;
            // the number keeps the room its longest words need, so the track stands still while it is dragged
            bool moved = !ReferenceEquals(_shownFor, item) || _shownUnits != EngineSettings.UnitsVersion || _shownLocale != LocaleManager.CurrentLocale
                || _shownMeasures != Shell.Fit.Measures || _typing != _shownTyping;
            _shownTyping = _typing;
            _shownUnits = EngineSettings.UnitsVersion;
            _shownLocale = LocaleManager.CurrentLocale;
            _shownMeasures = Shell.Fit.Measures;
            _sideWidth = side;
            _shownMuted = muted;
            if (moved)
            {
                float widest = MathF.Max(WidthOf(slider.Describe(slider.Min)), WidthOf(slider.Describe(slider.Max)));
                if (slider.TypedMax is float most)
                    widest = MathF.Max(widest, WidthOf(slider.Describe(most)));
                // every box in a card the same width so the tracks end together - xlinka
                _valueWidth = _typing ? MathF.Max(SettingsMetrics.ValueWidth + BoxRoom - BoxPad * 2f, widest) : MathF.Max(SettingsMetrics.ValueWidth, widest);
            }
            ShowValue(slider, current);
        }

        public override void Unbind()
        {
            _shownFor = null;
            _pendingFor = null;
            Shell.Unbind();
            if (Input.IsFocused)
                Input.Cancel();
            _editing = null;
        }

        // typing starts from the bare number, the unit comes back with the next bind - xlinka
        public void StartEdit()
        {
            if (Item is not ListingSlider slider || Scale(slider) is not float scale)
                return;
            _editing = slider.Key;
            Input.Text.Value = (slider.Read() * scale).ToString("0.###", CultureInfo.CurrentCulture);
        }

        public void Commit(string text)
        {
            if (Item is ListingSlider { Interactable: true } slider && slider.Key == _editing && Scale(slider) is float scale
                && Number(text) is float typed)
            {
                float value = typed / scale;
                value = System.Math.Clamp(value, slider.TypedMin ?? slider.Min, slider.TypedMax ?? slider.Max);
                slider.Write(value);
            }
            _editing = null;
            _shownFor = null;
            if (Item != null)
                Bind(Item);
        }

        public void EndEdit()
        {
            if (Item != null && !Input.IsFocused)
            {
                _shownFor = null;
                Bind(Item);
            }
        }

        public void HoverMute(bool on)
        {
            if (Mute == null)
                return;
            Mute.Hovered = on;
            PaintMute();
        }

        private void PaintMute()
        {
            if (Mute == null)
                return;
            var red = DashTheme.Negative;
            if (Mute.Muted)
                SettingsUI.SetPaint(Mute.Plate, BigPaint.Soft(red, Mute.Hovered), BigPaint.SoftRim(red, Mute.Hovered));
            else
                SettingsUI.SetPaint(Mute.Plate, Mute.Hovered ? DashTheme.SurfaceHover : DashTheme.Surface, BigPaint.CardRim);
            var icon = Mute.Muted ? Mute.Quiet : Mute.Loud;
            if (!ReferenceEquals(Mute.Glyph.Texture.Target, icon))
                Mute.Glyph.Texture.Target = icon!;
            SettingsUI.SetTint(Mute.Glyph, Mute.Muted ? color.Lerp(red, DashTheme.Text, 0.25f) : BigPaint.RowGlyph);
        }

        // how many shown units one unit of the setting is, 100 for a percent. null when the words arent a plain
        // number of it, a height in feet and inches or an Off at zero, those stay slider only - xlinka
        public static float? Scale(ListingSlider slider)
        {
            if (slider.Format == null)
                return 1f;
            if (Number(slider.Describe(0f)) is not float zero || Number(slider.Describe(1f)) is not float one
                || Number(slider.Describe(2f)) is not float two)
                return null;
            if (MathF.Abs(zero) > 1e-4f || MathF.Abs(one) < 1e-6f || MathF.Abs(two - one * 2f) > MathF.Abs(one) * 0.01f)
                return null;
            return one;
        }

        // the first number in the words, either decimal mark - xlinka
        public static float? Number(string? words)
        {
            if (string.IsNullOrWhiteSpace(words))
                return null;
            int start = -1, end = 0;
            for (int i = 0; i < words.Length; i++)
            {
                char c = words[i];
                bool digit = char.IsDigit(c);
                if (start < 0)
                {
                    if (digit || (c is '-' or '+' or '.' or ',') && i + 1 < words.Length && char.IsDigit(words[i + 1]))
                        start = i;
                    continue;
                }
                if (!digit && c is not ('.' or ','))
                {
                    end = i;
                    break;
                }
                end = i + 1;
            }
            if (start < 0)
                return null;
            string number = words[start..System.Math.Max(end, start + 1)].Replace(',', '.').TrimEnd('.');
            return float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed) ? parsed : null;
        }

        private float WidthOf(string words) => MathF.Min(ValueMost, Shell.Fit.MeasureWidth(Value.Font.Target, words, ValueSize) + 2f);

        private float SideWidth(ListingSlider slider)
        {
            if (Mute != null)
            {
                Mute.Muted = Muted(slider);
                ListingStyle.SetInteractable(Mute.Press, slider.Interactable);
                PaintMute();
                return MuteWidth;
            }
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
            float room = side > 0f ? side + SettingsMetrics.ValueGap * 0.5f : 0f;
            float box = value + (_typing ? BoxPad * 2f : 0f);
            float half = SettingsMetrics.ControlBand * 0.5f;
            SettingsUI.SetOffsets(Box, new float2(-(box + room), -half), new float2(-room, half));
            float bar = SettingsMetrics.SliderBand * 0.5f;
            SettingsUI.SetOffsets(BarHost, new float2(-HandleRoom, -bar), new float2(-(box + SettingsMetrics.ValueGap + room) + HandleRoom, bar));
        }
    }
}
