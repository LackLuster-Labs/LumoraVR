// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// while a control is being set up the words that say what to do take the meter's place - xlinka
internal sealed class VehicleControlRowTemplate : SettingsRowTemplate
{
    private const float LineHeight = 52f;
    private const float LabelWidth = 310f;
    private const float LabelShare = 0.66f;
    // used when the buttons go on a separate line and leave the names more room
    private const float LabelWidthBelow = 360f;
    private const float PadSize = 36f;
    private const float LampSize = 18f;
    // set, invert, dead zone or stock, clear. wide enough for the longest language
    private static readonly float[] ChipWidths = { 96f, 92f, 116f, 78f };
    private const float OneLineFrom = 860f;
    // smaller than this the meter stays beside the name and the words get a line of their own
    private const float TightBelow = 600f;
    private const float TightHeight = 58f;

    private static readonly color AskFill = BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.2f);
    private static readonly color AskRim = BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.62f);

    private readonly SettingsScreen _screen;

    public VehicleControlRowTemplate(SettingsFonts fonts, SettingsScreen screen) : base(fonts) => _screen = screen;

    private static bool OneLine(SettingsRowFit? fit) => fit is not { Width: > 0f } || fit.Width >= OneLineFrom;

    private static bool Tight(SettingsRowFit? fit) => fit is { Width: > 0f and < TightBelow };

    private static float ChipsWidth
    {
        get
        {
            float chips = DashTheme.Gap * (ChipWidths.Length - 1);
            foreach (float chip in ChipWidths)
                chips += chip;
            return chips;
        }
    }

    private static float RightOf(float width, bool oneLine)
        => width - SettingsMetrics.RowInset - (oneLine ? ChipsWidth + SettingsMetrics.ValueGap : 0f);

    private static float LabelRoom(float width, bool oneLine)
        => System.MathF.Min(oneLine ? LabelWidth : LabelWidthBelow, (RightOf(width, oneLine) - SettingsMetrics.RowInset) * LabelShare);

    private float WidthNow => Fit is { Width: > 0f } ? Fit.Width : OneLineFrom;

    // extra row height when the words wrap past one line
    private float Extra(string words, bool asking)
    {
        bool oneLine = OneLine(Fit);
        float room = asking || Tight(Fit) ? RightOf(WidthNow, oneLine) - SettingsMetrics.RowInset : LabelRoom(WidthNow, oneLine);
        return System.MathF.Max(0f, Room.Block(Fonts.Body, words, SettingsMetrics.HintSize, room) - System.MathF.Ceiling(SettingsRowFit.LineOf(Fonts.Body, SettingsMetrics.HintSize)));
    }

    public override float HeightFor(ListingItem item)
    {
        float extra = 0f;
        if (item.Tag is InputAction action && _screen.DescribeVehicle(action) is var state)
            extra = Extra(state.Words, state.Asking);
        return extra + (OneLine(Fit) ? LineHeight : (Tight(Fit) ? TightHeight : LineHeight) + SettingsMetrics.ControlBand + SettingsMetrics.RowPad);
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var topLeft = new float2(0f, 1f);
        var card = SettingsUI.Card(row);
        var label = SettingsUI.Label(row, "Label", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text,
            TextHorizontalAlignment.Left, topLeft, topLeft, float2.Zero, float2.Zero, shrinkToFit: true);
        var words = SettingsUI.Label(row, "Words", Fonts.Body, SettingsMetrics.HintSize, DashTheme.TextDim,
            TextHorizontalAlignment.Left, topLeft, topLeft, float2.Zero, float2.Zero);
        words.WordWrap.Value = true;

        // redraws every frame the control moves, so its batched on its own and the rest of the list isnt redrawn with it
        var meter = SettingsUI.Child(row, "Meter", topLeft, topLeft, float2.Zero, float2.Zero);
        meter.AttachComponent<DrawBatchRoot>();
        var bar = VehicleBar.Build(SettingsUI.Band(meter, "Bar", VehicleBar.Height, 0f, 0f));
        var lamp = SettingsUI.Child(meter, "Lamp", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(0f, -LampSize * 0.5f), new float2(LampSize, LampSize * 0.5f));
        var pad = SettingsUI.Child(meter, "Pad", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(0f, -PadSize * 0.5f), new float2(PadSize, PadSize * 0.5f));

        var made = new ControlRow
        {
            Template = this,
            Card = card,
            Label = label,
            Words = words,
            Meter = meter,
            Bar = bar,
            Lamp = SettingsUI.Panel(lamp, DashTheme.Field, BigPaint.CardRim, LampSize * 0.5f),
            Pad = VehicleHatPad.Build(pad, PadSize),
            Chips = new SettingsChip[ChipWidths.Length],
        };
        for (int i = 0; i < ChipWidths.Length; i++)
        {
            int index = i;
            var host = SettingsUI.Child(row, "Button", topLeft, topLeft, float2.Zero, float2.Zero);
            made.Chips[i] = SettingsChip.Build(host, Fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusChip);
            made.Chips[i].Button.Clicked += (_, _) =>
            {
                if (made.Item?.Tag is InputAction action)
                    _screen.PressVehicleChip(action, index);
            };
        }
        _screen.AddVehicleLive(made);
        return made;
    }

    private sealed class ControlRow : ListingRow, IVehicleLiveRow
    {
        public required VehicleControlRowTemplate Template;
        public required CardRow Card;
        public required Text Label;
        public required Text Words;
        public required Slot Meter;
        public required VehicleBar Bar;
        public required RoundedPanel Lamp;
        public required VehicleHatPad Pad;
        public required SettingsChip[] Chips;

        private float _width = -1f;
        private bool _asking;
        private float _extra;
        private ListingItem? _laidFor;

        private void Arrange(ListingItem item, string words, bool asking)
        {
            float width = Template.WidthNow, extra = Template.Extra(words, asking);
            if (ReferenceEquals(_laidFor, item) && extra != _extra)
                Template.Fit?.MarkStale();
            _laidFor = item;
            if (width == _width && asking == _asking && extra == _extra)
                return;
            _width = width;
            _asking = asking;
            _extra = extra;

            float inset = SettingsMetrics.RowInset;
            bool oneLine = OneLine(Template.Fit);
            float chips = ChipsWidth, line = LineHeight + extra;
            float scale = oneLine ? 1f : (width - inset * 2f - DashTheme.Gap * (ChipWidths.Length - 1)) / (chips - DashTheme.Gap * (ChipWidths.Length - 1));
            bool tight = Tight(Template.Fit);
            float chipTop = oneLine ? (line - SettingsMetrics.ControlBand) * 0.5f : tight ? TightHeight + extra : line;
            float x = oneLine ? width - inset - chips : inset;
            for (int i = 0; i < Chips.Length; i++)
            {
                float each = ChipWidths[i] * scale;
                SettingsUI.Place(Chips[i].Slot, x, chipTop, each, SettingsMetrics.ControlBand);
                x += each + DashTheme.Gap;
            }

            float right = RightOf(width, oneLine), labelWidth = LabelRoom(width, oneLine);
            SettingsUI.Place(Label.Slot, inset, 6f, labelWidth, 22f);
            SettingsUI.Place(Words.Slot, inset, tight ? 35f : 28f, asking || tight ? right - inset : labelWidth, 16f + extra);
            float meter = inset + labelWidth + SettingsMetrics.ValueGap;
            SettingsUI.Place(Meter, meter, 0f, right - meter, tight ? PadSize : line);
        }

        public override void Bind(ListingItem item)
        {
            if (item.Tag is not InputAction action)
                return;
            var state = Template._screen.DescribeVehicle(action);
            Arrange(item, state.Words, state.Asking);
            ListingStyle.SetText(Label, item.Label);
            ListingStyle.SetText(Words, state.Words);
            ListingStyle.SetTextColor(Words, state.Asking ? DashTheme.AccentHover : state.Warn ? DashTheme.Warning : state.Bound ? BigPaint.RowGlyph : DashTheme.TextMuted);
            SettingsUI.SetCard(Card, state.Asking ? AskFill : BigPaint.Card, state.Asking ? AskRim : BigPaint.CardRim);

            ListingStyle.SetActive(Meter, !state.Asking);
            ListingStyle.SetActive(Bar.Slot, action.Kind == InputActionKind.Analog);
            ListingStyle.SetActive(Lamp.Slot, action.Kind == InputActionKind.Digital);
            ListingStyle.SetActive(Pad.Slot, action.Kind == InputActionKind.Analog2D);

            Chip(0, state.First, true, state.Asking);
            Chip(1, "Settings.Vehicles.Invert".AsLocale("Invert"), state.CanInvert);
            Chip(2, state.Third, state.HasThird);
            Chip(3, "Settings.Row.Clear".AsLocale("Clear"), state.Bound && !state.Asking);
            Tick();
        }

        // a button that cant do anything is hidden but keeps its place, so the others still line up down the page
        private void Chip(int index, in LocaleText words, bool shown, bool accent = false)
        {
            var chip = Chips[index];
            ListingStyle.SetActive(chip.Slot, shown);
            if (!shown)
                return;
            ListingStyle.SetText(chip.Text, words.Resolve());
            if (accent)
                chip.SetPaint(AskFill, DashTheme.SurfacePressed, AskRim, DashTheme.Text);
            else
                chip.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim, index == 0 ? DashTheme.Text : DashTheme.TextDim);
        }

        public void Tick()
        {
            if (Item?.Tag is not InputAction action || !Meter.ActiveSelf.Value)
                return;
            var value = Template._screen.VehicleValue(action);
            switch (action.Kind)
            {
                case InputActionKind.Digital:
                    SettingsUI.SetFill(Lamp, value.x > 0f ? DashTheme.Positive : DashTheme.Field);
                    break;
                case InputActionKind.Analog2D:
                    Pad.Show(value);
                    break;
                default:
                    bool oneWay = action is LevelAction or AnalogAction { OneWay: true };
                    Bar.Show(oneWay ? VehicleBar.Look.OneWay : VehicleBar.Look.TwoWay, value.x,
                        Template._screen.VehicleDeadzone(action), lit: true);
                    break;
            }
        }
    }
}
