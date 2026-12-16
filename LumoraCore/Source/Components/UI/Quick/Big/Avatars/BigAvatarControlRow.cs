// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the avatars own menu controls as rows. they live in the world you are in so every write has to go through that
// worlds own update - xlinka
internal sealed class BigAvatarControlItem : ListingItem
{
    public readonly List<Component> Controls = new();

    public BigAvatarControlItem(string key) : base(key)
    {
    }
}

internal sealed class BigAvatarGroupItem : ListingItem
{
    public readonly string Words;

    public BigAvatarGroupItem(string key, string words) : base(key) => Words = words;
}

internal sealed class BigAvatarGroupTemplate : ListingRowTemplate
{
    private readonly Dashboard _dash;

    public BigAvatarGroupTemplate(Dashboard dash) => _dash = dash;

    public override float Height => 24f;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var text = SettingsUI.Label(row, "Words", _dash.FontSemibold.Target ?? _dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(2f, -2f), new float2(0f, -4f));
        text.HitTarget.Value = false;
        return new Line(text);
    }

    private sealed class Line : ListingRow
    {
        private readonly Text _text;

        public Line(Text text) => _text = text;

        public override void Bind(ListingItem item) => ListingStyle.SetText(_text, (item as BigAvatarGroupItem)?.Words ?? string.Empty);
    }
}

internal sealed class BigAvatarControlTemplate : ListingRowTemplate
{
    private const float Gap = 8f;
    private const float SwitchRoom = ToggleSwitch.TrackWidth + 14f;

    private readonly Dashboard _dash;

    public int Columns { get; set; } = 2;

    public BigAvatarControlTemplate(Dashboard dash) => _dash = dash;

    public override float Height => 48f;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }
    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new Line(this);

    private sealed class Bar
    {
        public Slot Slot = null!;
        public Slider Slider = null!;
        public Text Value = null!;
    }

    private sealed class Cell
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Text Name = null!;
        public Slot SwitchSlot = null!;
        public ToggleSwitch Switch = null!;
        public RoundedButton Press = null!;
        public readonly Bar[] Bars = new Bar[2];
        public Component? Control;
        public bool Hovered;
    }

    internal sealed class Line : ListingRow
    {
        private readonly BigAvatarControlTemplate _owner;
        private readonly List<Cell> _cells = new();

        public Line(BigAvatarControlTemplate owner) => _owner = owner;

        private Cell Make(int index)
        {
            var dash = _owner._dash;
            var cell = new Cell { Slot = SettingsUI.Child(Slot, "Control" + index, float2.Zero, float2.One, float2.Zero, float2.Zero) };
            cell.Slot.AttachComponent<DrawBatchRoot>();
            cell.Plate = SettingsUI.Panel(cell.Slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl + 1f);
            cell.Name = SettingsUI.Label(cell.Slot, "Name", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, float2.Zero, float2.Zero, shrinkToFit: true);
            cell.Name.HitTarget.Value = false;
            cell.SwitchSlot = SettingsUI.Child(cell.Slot, "Switch", new float2(1f, 0f), new float2(1f, 1f), new float2(-SwitchRoom, 0f), new float2(-14f, 0f));
            cell.Switch = ToggleSwitch.Build(cell.SwitchSlot, dash.Font.Target);
            if (cell.SwitchSlot.FindChild("State", recursive: false) is { } state)
                state.ActiveSelf.Value = false;
            cell.Press = cell.Slot.AttachComponent<RoundedButton>();
            cell.Press.CornerRadius.Value = DashTheme.RadiusControl + 1f;
            cell.Press.Clicked += (_, _) => PressToggle(cell);
            cell.Press.HoverEntered += _ => { cell.Hovered = true; Paint(cell); };
            cell.Press.HoverExited += _ => { cell.Hovered = false; Paint(cell); };
            for (int i = 0; i < 2; i++)
                cell.Bars[i] = MakeBar(cell, i);
            _cells.Add(cell);
            return cell;
        }

        private Bar MakeBar(Cell cell, int index)
        {
            var dash = _owner._dash;
            var bar = new Bar { Slot = SettingsUI.Child(cell.Slot, "Bar" + index, float2.Zero, new float2(1f, 0f), float2.Zero, float2.Zero) };
            bar.Value = SettingsUI.Label(cell.Slot, "Value" + index, dash.Font.Target, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Right,
                new float2(1f, 1f), new float2(1f, 1f), new float2(-90f, -24f), new float2(-14f, -6f));
            bar.Value.HitTarget.Value = false;
            var builder = new UIBuilder(bar.Slot);
            builder.Font(dash.Font.Target).ForegroundColor(BigAvatarsPage.Hue);
            bar.Slider = builder.Slider(0f, 0f, 1f, null, DashTheme.Field);
            var rect = SettingsUI.Rect(bar.Slider.Slot);
            SettingsUI.SetAnchors(rect, float2.Zero, float2.One);
            SettingsUI.SetOffsets(rect, float2.Zero, float2.Zero);
            if (bar.Slider.Slot.FindChild("HandleArea", recursive: false)?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>() is { } handle)
                bar.Slider.AddStateTint(handle.Tint, DashTheme.OnAccent);
            bar.Slider.ValueChanged += (_, value) => Slide(cell, index, value);
            return bar;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not BigAvatarControlItem line)
                return;
            int columns = _owner.Columns;
            for (int i = 0; i < line.Controls.Count; i++)
            {
                var cell = i < _cells.Count ? _cells[i] : Make(i);
                cell.Control = line.Controls[i];
                var rect = SettingsUI.Rect(cell.Slot);
                SettingsUI.SetAnchors(rect, new float2((float)i / columns, 0f), new float2((float)(i + 1) / columns, 1f));
                SettingsUI.SetOffsets(rect, new float2(i == 0 ? 0f : Gap * 0.5f, 0f), new float2(i == columns - 1 ? 0f : -Gap * 0.5f, 0f));
                ListingStyle.SetActive(cell.Slot, true);
                Show(cell);
            }
            for (int i = line.Controls.Count; i < _cells.Count; i++)
            {
                _cells[i].Control = null;
                ListingStyle.SetActive(_cells[i].Slot, false);
            }
        }

        public override void Unbind()
        {
            foreach (var cell in _cells)
                cell.Control = null;
        }

        private static void Show(Cell cell)
        {
            if (cell.Control is not { IsDestroyed: false } control)
                return;
            bool toggle = control is AvatarToggle;
            bool pad = control is AvatarPad;
            ListingStyle.SetActive(cell.SwitchSlot, toggle);
            ListingStyle.SetInteractable(cell.Press, toggle);
            SettingsUI.SetOffsets(SettingsUI.Rect(cell.Name.Slot), new float2(14f, toggle ? 0f : 22f), new float2(toggle ? -(SwitchRoom + 8f) : -60f, toggle ? 0f : -5f));
            switch (control)
            {
                case AvatarToggle t:
                    ListingStyle.SetText(cell.Name, t.Label);
                    cell.Switch.SetValue(t.Holder.State.Value, true);
                    break;
                case AvatarSlider s:
                    ListingStyle.SetText(cell.Name, s.Label);
                    SetBar(cell, 0, 0f, 1f, s.Current, whole: true);
                    break;
                case AvatarPad p:
                    ListingStyle.SetText(cell.Name, p.Label);
                    SetBar(cell, 0, p.Min.x, p.Max.x, p.Position.x, whole: false);
                    SetBar(cell, 1, p.Min.y, p.Max.y, p.Position.y, whole: false);
                    break;
            }
            for (int i = 0; i < 2; i++)
            {
                ListingStyle.SetActive(cell.Bars[i].Slot, !toggle && (i == 0 || pad));
                ListingStyle.SetActive(cell.Bars[i].Value.Slot, !toggle && i == 0 && !pad);
            }
            Paint(cell);
        }

        private static void SetBar(Cell cell, int index, float min, float max, float value, bool whole)
        {
            var bar = cell.Bars[index];
            SettingsUI.SetAnchors(SettingsUI.Rect(bar.Slot), new float2(whole || index == 0 ? 0f : 0.5f, 0f), new float2(whole || index == 1 ? 1f : 0.5f, 0f));
            SettingsUI.SetOffsets(SettingsUI.Rect(bar.Slot), new float2(index == 0 ? 7f : 4f, 2f), new float2(index == 1 || whole ? -7f : -4f, 24f));
            // while the slider is held its ahead of the avatars value, dont write over it
            if (!bar.Slider.Pushed.Value)
                ListingStyle.SetSlider(bar.Slider, min, MathF.Max(max, min + 0.001f), value);
            if (whole)
                ListingStyle.SetText(bar.Value, (int)MathF.Round((bar.Slider.Pushed.Value ? bar.Slider.Value.Value : value) * 100f) + "%");
        }

        private static void Paint(Cell cell)
            => SettingsUI.SetFill(cell.Plate, cell.Hovered && cell.Control is AvatarToggle ? DashTheme.SurfaceHover : DashTheme.Surface);

        private static void PressToggle(Cell cell)
        {
            if (cell.Control is not AvatarToggle { IsDestroyed: false, World: { IsDestroyed: false } world } toggle)
                return;
            bool on = !toggle.Holder.State.Value;
            bool moment = toggle.Momentary.Value;
            if (!moment)
                cell.Switch.SetValue(on, true);
            world.RunSynchronously(() =>
            {
                if (toggle.IsDestroyed)
                    return;
                if (moment)
                    toggle.Press(null);
                else
                    toggle.Set(on);
            });
        }

        private static void Slide(Cell cell, int index, float value)
        {
            if (cell.Control is not { IsDestroyed: false, World: { IsDestroyed: false } world } control)
                return;
            if (control is AvatarSlider slider)
            {
                ListingStyle.SetText(cell.Bars[0].Value, (int)MathF.Round(value * 100f) + "%");
                world.RunSynchronously(() => { if (!slider.IsDestroyed) slider.Set(value); });
            }
            else if (control is AvatarPad pad)
            {
                world.RunSynchronously(() =>
                {
                    if (pad.IsDestroyed)
                        return;
                    var at = pad.Position;
                    pad.Set(index == 0 ? new float2(value, at.y) : new float2(at.x, value));
                });
            }
        }
    }
}
