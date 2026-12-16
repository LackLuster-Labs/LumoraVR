// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Vehicles;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// an axis that does something carries the name of what it does, so moving the stick shows which one it is - xlinka
internal sealed class VehicleDeviceRowTemplate : SettingsRowTemplate
{
    private const float Pad = 10f;
    private const float TitleHeight = 24f;
    private const float AxisHeight = 20f;
    private const float AxisLabel = 150f;
    private const float ColumnGap = 28f;
    private const float LampWidth = 24f;
    private const float LampHeight = 20f;
    private const float LampGap = 4f;
    private const float HatSize = 36f;
    private const float Between = 8f;
    private const float SwapWidth = 150f;
    private const float TwoColumnsFrom = 640f;

    private readonly SettingsScreen _screen;

    public VehicleDeviceRowTemplate(SettingsFonts fonts, SettingsScreen screen) : base(fonts) => _screen = screen;

    private float Width => Fit is { Width: > 0f } ? Fit.Width : 800f;

    private float Inner => Width - SettingsMetrics.RowInset * 2f;

    private int Columns => Width >= TwoColumnsFrom ? 2 : 1;

    private int AxisRows(PeripheralState state) => (state.AxisCount + Columns - 1) / Columns;

    private static float HatsWidth(PeripheralState state) => state.HatCount * (HatSize + Between);

    private int LampsAcross(PeripheralState state)
        => System.Math.Max(1, (int)((Inner - HatsWidth(state) + LampGap) / (LampWidth + LampGap)));

    private float PressesHeight(PeripheralState state)
    {
        int rows = (state.ButtonCount + LampsAcross(state) - 1) / LampsAcross(state);
        return MathF.Max(state.HatCount > 0 ? HatSize : 0f, rows * (LampHeight + LampGap) - (rows > 0 ? LampGap : 0f));
    }

    public override float HeightFor(ListingItem item)
    {
        if (item.Tag is not VehicleDevice device)
            return SettingsMetrics.RowHeight;
        float presses = PressesHeight(device.State);
        return Pad + TitleHeight + Between + AxisRows(device.State) * AxisHeight + (presses > 0f ? Between + presses : 0f) + Pad;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var topLeft = new float2(0f, 1f);
        var name = SettingsUI.Label(row, "Name", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text,
            TextHorizontalAlignment.Left, topLeft, topLeft, float2.Zero, float2.Zero, shrinkToFit: true);
        var kind = SettingsUI.Label(row, "Kind", Fonts.Body, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Right, topLeft, topLeft, float2.Zero, float2.Zero, shrinkToFit: true);
        var swapHost = SettingsUI.Child(row, "Swap", topLeft, topLeft, float2.Zero, float2.Zero);
        var live = SettingsUI.Child(row, "Live", float2.Zero, float2.One, float2.Zero, float2.Zero);
        live.AttachComponent<DrawBatchRoot>();

        var made = new DeviceRow
        {
            Template = this,
            Name = name,
            Kind = kind,
            Swap = SettingsChip.Build(swapHost, Fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusChip),
            Live = live,
        };
        made.Swap.Button.Clicked += (_, _) =>
        {
            if (made.Item?.Tag is VehicleDevice device)
                _screen.SwapVehicleTwins(device);
        };
        _screen.AddVehicleLive(made);
        return made;
    }

    private sealed class DeviceRow : ListingRow, IVehicleLiveRow
    {
        public required VehicleDeviceRowTemplate Template;
        public required Text Name;
        public required Text Kind;
        public required SettingsChip Swap;
        public required Slot Live;

        private readonly List<(Text Label, VehicleBar Bar)> _axes = new();
        private readonly List<VehicleHatPad> _hats = new();
        private readonly List<(RoundedPanel Lamp, Text Number)> _lamps = new();
        private VehicleDevice? _laidFor;
        private float _laidWidth = -1f;

        private static void Place(Slot slot, float x, float top, float width, float height)
            => SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(x, -(top + height)), new float2(x + width, -top));

        public override void Bind(ListingItem item)
        {
            if (item.Tag is not VehicleDevice device)
                return;
            ListingStyle.SetText(Name, device.Name);
            ListingStyle.SetText(Kind, SettingsScreen.VehicleKindName(device.Kind).Resolve());
            ListingStyle.SetActive(Swap.Slot, device.Twin != null);
            ListingStyle.SetText(Swap.Text, "Settings.Vehicles.Swap".AsLocale("Swap the two").Resolve());
            Swap.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim, DashTheme.Text);
            Lay(device);
            for (int i = 0; i < device.State.AxisCount; i++)
            {
                string job = Template._screen.VehicleJobsOf(device, i);
                ListingStyle.SetText(_axes[i].Label, job.Length > 0 ? job : new PeripheralControl(device.Key, PeripheralPart.Axis, i).Describe());
                ListingStyle.SetTextColor(_axes[i].Label, job.Length > 0 ? DashTheme.Text : DashTheme.TextMuted);
            }
            Tick();
        }

        private void Lay(VehicleDevice device)
        {
            float width = Template.Width;
            if (ReferenceEquals(_laidFor, device) && _laidWidth == width)
                return;
            _laidFor = device;
            _laidWidth = width;
            var state = device.State;
            float inset = SettingsMetrics.RowInset, inner = Template.Inner;
            float right = device.Twin != null ? SwapWidth + Between : 0f;
            Place(Name.Slot, inset, Pad, inner * 0.6f, TitleHeight);
            Place(Kind.Slot, inset + inner * 0.6f, Pad, inner * 0.4f - right, TitleHeight);
            Place(Swap.Slot, inset + inner - SwapWidth, Pad - 2f, SwapWidth, SettingsMetrics.ControlBand);

            float top = Pad + TitleHeight + Between;
            int columns = Template.Columns, rows = Template.AxisRows(state);
            float column = (inner - ColumnGap * (columns - 1)) / columns;
            for (int i = 0; i < System.Math.Max(state.AxisCount, _axes.Count); i++)
            {
                if (i == _axes.Count)
                    _axes.Add(MakeAxis());
                bool used = i < state.AxisCount;
                ListingStyle.SetActive(_axes[i].Label.Slot, used);
                ListingStyle.SetActive(_axes[i].Bar.Slot, used);
                if (!used)
                    continue;
                float x = inset + i / rows * (column + ColumnGap);
                float y = top + i % rows * AxisHeight;
                Place(_axes[i].Label.Slot, x, y, AxisLabel - Between, AxisHeight);
                Place(_axes[i].Bar.Slot, x + AxisLabel, y + (AxisHeight - VehicleBar.Height) * 0.5f, column - AxisLabel, VehicleBar.Height);
            }

            top += rows * AxisHeight + Between;
            for (int i = 0; i < System.Math.Max(state.HatCount, _hats.Count); i++)
            {
                if (i == _hats.Count)
                    _hats.Add(VehicleHatPad.Build(Part("Hat"), HatSize));
                ListingStyle.SetActive(_hats[i].Slot, i < state.HatCount);
                Place(_hats[i].Slot, inset + i * (HatSize + Between), top, HatSize, HatSize);
            }
            int across = Template.LampsAcross(state);
            float lamps = inset + HatsWidth(state);
            for (int i = 0; i < System.Math.Max(state.ButtonCount, _lamps.Count); i++)
            {
                if (i == _lamps.Count)
                    _lamps.Add(MakeLamp(i));
                ListingStyle.SetActive(_lamps[i].Lamp.Slot, i < state.ButtonCount);
                Place(_lamps[i].Lamp.Slot, lamps + i % across * (LampWidth + LampGap), top + i / across * (LampHeight + LampGap), LampWidth, LampHeight);
            }
        }

        private Slot Part(string name)
        {
            var topLeft = new float2(0f, 1f);
            return SettingsUI.Child(Live, name, topLeft, topLeft, float2.Zero, float2.Zero);
        }

        private (Text, VehicleBar) MakeAxis()
        {
            var topLeft = new float2(0f, 1f);
            var label = SettingsUI.Label(Live, "Axis", Template.Fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
                TextHorizontalAlignment.Left, topLeft, topLeft, float2.Zero, float2.Zero, shrinkToFit: true);
            return (label, VehicleBar.Build(Part("Bar")));
        }

        private (RoundedPanel, Text) MakeLamp(int index)
        {
            var slot = Part("Lamp");
            var lamp = SettingsUI.Panel(slot, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusChip);
            var number = SettingsUI.FillLabel(slot, "Number", Template.Fonts.Body, SettingsMetrics.LabelMinSize, DashTheme.TextMuted);
            number.Content.Value = (index + 1).ToString(CultureInfo.InvariantCulture);
            return (lamp, number);
        }

        public void Tick()
        {
            if (Item?.Tag is not VehicleDevice device || !ReferenceEquals(device, _laidFor))
                return;
            var state = device.State;
            for (int i = 0; i < state.AxisCount && i < _axes.Count; i++)
            {
                state.TryAxis(i, out float at);
                _axes[i].Bar.Show(VehicleBar.Look.Mark, at, 0f, lit: state.AxisTravel(i) > 0.1f);
            }
            for (int i = 0; i < state.HatCount && i < _hats.Count; i++)
            {
                state.TryHat(i, out var push, out _);
                _hats[i].Show(push);
            }
            for (int i = 0; i < state.ButtonCount && i < _lamps.Count; i++)
            {
                state.TryButton(i, out bool held, out _, out _);
                SettingsUI.SetFill(_lamps[i].Lamp, held ? DashTheme.Positive : DashTheme.Field);
                ListingStyle.SetTextColor(_lamps[i].Number, held ? DashTheme.TextOnLight : DashTheme.TextMuted);
            }
        }
    }
}
