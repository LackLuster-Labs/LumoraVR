// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialHereTemplate : ListingRowTemplate
{
    private const float Tall = 72f;
    private const float Under = 44f;
    private const float Face = 48f;
    private const float VolumeWidth = 176f;

    private readonly Dashboard _dash;
    private readonly Action<SocialEntry, SocialAct> _press;

    public SocialHereTemplate(Dashboard dash, Action<SocialEntry, SocialAct> press)
    {
        _dash = dash;
        _press = press;
    }

    public override bool UsesRowBackground => false;

    public override float HeightFor(ListingItem item) => item is SocialHereItem { Stacked: true, Person.User.IsLocal: false } ? Tall + Under : Tall;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new HereRow(_dash, row, _press);

    internal sealed class HereRow : ListingRow
    {
        private const int Most = 4;

        private readonly QuickFace _face;
        private readonly RectTransform _who;
        private readonly Text _name;
        private readonly Text _line;
        private readonly Slot _volume;
        private readonly Slider _slider;
        private readonly Text _percent;
        private readonly Slot _controls;
        private readonly SocialChip[] _chips = new SocialChip[Most];
        private readonly RoundedButton _button;
        private bool _binding;

        public SocialEntry? Person { get; private set; }
        public SocialChip[] Chips => _chips;
        public Slider Volume => _slider;
        public string NameShown => _name.Content.Value;
        public string LineShown => _line.Content.Value;

        public HereRow(Dashboard dash, Slot row, Action<SocialEntry, SocialAct> press)
        {
            var plate = SettingsUI.Panel(row, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
            _button = row.AttachComponent<RoundedButton>();
            _button.CornerRadius.Value = DashTheme.RadiusCard;
            _button.Clicked += (_, _) => { if (Person != null) press(Person, SocialAct.Open); };
            _button.HoverEntered += _ => SettingsUI.SetFill(plate, BigPaint.CardHover);
            _button.HoverExited += _ => SettingsUI.SetFill(plate, BigPaint.Card);

            var who = SettingsUI.Child(row, "Who", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -Tall), float2.Zero);
            var line = QuickCentre.Row(who, "Row", 12f, MainAxisAlignment.Start, 12f, 12f);
            _who = SettingsUI.Rect(line);
            _face = QuickFace.InRow(dash, line, Face, behind: BigPaint.Card);
            var lines = QuickCentre.Lines(line, "Lines", 3f);
            SocialLay.Wide(lines);
            _name = QuickCentre.Word(lines, "Name", dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
            _line = QuickCentre.Word(lines, "Line", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();

            _controls = SettingsUI.Child(row, "Controls", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            var controls = QuickCentre.Row(_controls, "Row", 8f, MainAxisAlignment.End, 12f, 12f);
            _volume = QuickCentre.Box(controls, "Volume", VolumeWidth, SocialChip.Height);
            var sign = SettingsUI.Child(_volume, "Sign", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(0f, -8f), new float2(16f, 8f)).AttachComponent<Image>();
            sign.Texture.Target = dash.IconProvider("volume");
            sign.PreserveAspect.Value = true;
            sign.HitTarget.Value = false;
            sign.Tint.Value = ActionColour.Of(ActionColour.Volume);
            var host = SettingsUI.Child(_volume, "Slider", float2.Zero, float2.One, new float2(24f, 7f), new float2(-42f, -7f));
            var builder = new UIBuilder(host);
            builder.ForegroundColor(ActionColour.Of(ActionColour.Volume));
            _slider = builder.Slider(1f, 0f, User.MaxLocalVolume, null, DashTheme.Field);
            var rect = SettingsUI.Rect(_slider.Slot);
            SettingsUI.SetAnchors(rect, float2.Zero, float2.One);
            SettingsUI.SetOffsets(rect, float2.Zero, float2.Zero);
            _slider.ValueChanged += (_, value) =>
            {
                if (_binding || Person?.User is not { IsDestroyed: false, IsLocal: false } user)
                    return;
                user.LocalVolume = value;
                ListingStyle.SetText(_percent!, SessionLocale.Percent(user.LocalVolume));
            };
            _percent = SettingsUI.Label(_volume, "Percent", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Right,
                new float2(1f, 0f), new float2(1f, 1f), new float2(-40f, 0f), new float2(-2f, 0f));
            _percent.HitTarget.Value = false;
            for (int i = 0; i < Most; i++)
                _chips[i] = new SocialChip(dash, controls, "Chip" + i, act => { if (Person != null) press(Person, act); });
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SocialHereItem { Person: var person, Stacked: var stacked })
                return;
            Person = person;
            _face.Bind(person.AccountId ?? person.Name, person.Name, person.Hash, person.Moving, person.Mode);
            ListingStyle.SetText(_name, person.Name);
            ListingStyle.SetTextColor(_name, person.NameInk);
            ListingStyle.SetText(_line, person.Line);
            ListingStyle.SetActive(_line.Slot, person.Line.Length > 0);
            ListingStyle.SetInteractable(_button, !string.IsNullOrEmpty(person.AccountId));
            bool others = person.User is { IsLocal: false };
            ListingStyle.SetActive(_controls, others);
            var rect = SettingsUI.Rect(_controls);
            SettingsUI.SetOffsets(rect, new float2(0f, stacked ? -(Tall + Under - 8f) : -Tall), new float2(0f, stacked ? -(Tall - 6f) : 0f));
            SettingsUI.SetOffsets(_who, new float2(12f, 0f), new float2(others && !stacked ? -RoomFor(person) : -12f, 0f));
            if (others)
            {
                _binding = true;
                ListingStyle.SetSlider(_slider, 0f, User.MaxLocalVolume, person.User!.LocalVolume);
                _binding = false;
                ListingStyle.SetText(_percent, SessionLocale.Percent(person.User.LocalVolume));
            }
            for (int i = 0; i < Most; i++)
            {
                bool on = others && i < person.Deeds.Count;
                _chips[i].Show(on);
                if (on)
                    _chips[i].Set(person.Deeds[i]);
            }
        }

        // estimated from the letter count, errs wide, the name shrinks to what is left
        internal static float RoomFor(SocialEntry person)
        {
            float room = VolumeWidth + 24f;
            foreach (var deed in person.Deeds)
                room += 8f + 28f + FavouriteNotice.Ems(deed.Label) * DashTheme.FontSmall;
            return room;
        }

        public override void Unbind() => Person = null;
    }
}
