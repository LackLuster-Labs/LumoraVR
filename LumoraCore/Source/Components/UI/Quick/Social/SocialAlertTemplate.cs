// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialAlertTemplate : ListingRowTemplate
{
    private const float Pad = 10f;
    private const float Face = 44f;
    private const float Tall = Pad + Face + 6f + SocialChip.Height + Pad;

    private readonly Dashboard _dash;
    private readonly Action<SocialEntry, SocialAct> _press;

    public SocialAlertTemplate(Dashboard dash, Action<SocialEntry, SocialAct> press)
    {
        _dash = dash;
        _press = press;
    }

    public override bool UsesRowBackground => false;

    // no buttons once its being handled, so the row is shorter
    public override float HeightFor(ListingItem item) => item is SocialAlertItem { Person.Deeds.Count: 0 } ? Pad + Face + Pad : Tall;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new AlertRow(_dash, row, _press);

    internal sealed class AlertRow : ListingRow
    {
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly Text _line;
        private readonly Text _when;
        private readonly SocialChip[] _chips = new SocialChip[2];

        public SocialEntry? Person { get; private set; }
        public SocialChip[] Chips => _chips;
        public string LineShown => _line.Content.Value;

        public AlertRow(Dashboard dash, Slot row, Action<SocialEntry, SocialAct> press)
        {
            var plate = SettingsUI.Panel(row, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
            var button = row.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusCard;
            button.Clicked += (_, _) => { if (Person != null) press(Person, SocialAct.Open); };
            button.HoverEntered += _ => SettingsUI.SetFill(plate, BigPaint.CardHover);
            button.HoverExited += _ => SettingsUI.SetFill(plate, BigPaint.Card);

            var who = SettingsUI.Child(row, "Who", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(Pad + Face)), new float2(0f, -Pad));
            var line = QuickCentre.Row(who, "Row", 10f, MainAxisAlignment.Start, Pad, Pad);
            _face = QuickFace.InRow(dash, line, Face, behind: BigPaint.Card);
            var lines = QuickCentre.Lines(line, "Lines", 4f);
            SocialLay.Wide(lines);
            var first = QuickCentre.Strip(lines, "First", 8f);
            _name = QuickCentre.Word(first, "Name", dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target, 14f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
            SocialLay.Wide(_name.Slot);
            _when = QuickCentre.Word(first, "When", dash.Font.Target, 11.5f, DashTheme.TextMuted, TextHorizontalAlignment.Right);
            _line = QuickCentre.Word(lines, "Line", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();

            var under = SettingsUI.Child(row, "Answers", new float2(0f, 1f), new float2(1f, 1f),
                new float2(Pad + Face + 10f, -(Tall - Pad)), new float2(-Pad, -(Pad + Face + 6f)));
            var chips = QuickCentre.Row(under, "Row", 8f, MainAxisAlignment.Start);
            for (int i = 0; i < _chips.Length; i++)
                _chips[i] = new SocialChip(dash, chips, "Chip" + i, act => { if (Person != null) press(Person, act); });
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SocialAlertItem { Person: var person, When: var when })
                return;
            Person = person;
            _face.Bind(person.AccountId ?? person.Name, person.Name, person.Hash, person.Moving, person.Mode);
            ListingStyle.SetText(_name, person.Name);
            ListingStyle.SetTextColor(_name, person.NameInk);
            ListingStyle.SetText(_when, when);
            ListingStyle.SetText(_line, person.Line);
            ListingStyle.SetTextColor(_line, person.LineLoud ? DashTheme.Warning : DashTheme.TextDim);
            for (int i = 0; i < _chips.Length; i++)
            {
                _chips[i].Show(i < person.Deeds.Count);
                if (i < person.Deeds.Count)
                    _chips[i].Set(person.Deeds[i]);
            }
        }

        public override void Unbind() => Person = null;
    }
}
