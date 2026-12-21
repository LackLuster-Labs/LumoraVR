// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsPersonTemplate : SettingsRowTemplate
{
    private const float Tall = 52f;
    private const float FaceSize = 32f;
    private const float FaceGap = 12f;
    private const float NameHeight = 19f;
    private const float LineHeight = 16f;
    private const float ButtonHeight = 32f;
    private const float ButtonPad = 32f;
    private const float ButtonLeast = 92f;
    private const float ButtonMost = 240f;
    private const float ButtonGap = 16f;

    private readonly Dashboard? _dash;

    public SettingsPersonTemplate(SettingsFonts fonts, Dashboard? dash) : base(fonts) => _dash = dash;

    public override float Height => Tall;

    public override float HeightFor(ListingItem item) => Tall;

    private float ButtonWidth(SettingsPerson person)
        => System.Math.Clamp(Room.MeasureWidth(Fonts.Medium, person.Word.Resolve(), DashTheme.FontSmall) + ButtonPad, ButtonLeast, ButtonMost);

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var card = SettingsUI.Card(row);
        var faceHost = SettingsUI.Child(row, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f), float2.Zero, float2.Zero);
        var face = _dash == null ? null : new QuickFace(_dash, faceHost, FaceSize, dot: false, behind: BigPaint.Card);
        var name = SettingsUI.Label(row, "Name", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        name.HitTarget.Value = false;
        var line = SettingsUI.Label(row, "Line", Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        line.HitTarget.Value = false;
        var right = new float2(1f, 0.5f);
        var chip = SettingsChip.Build(SettingsUI.Child(row, "Button", right, right, float2.Zero, float2.Zero), Fonts.Medium,
            DashTheme.FontSmall, DashTheme.RadiusControl);
        var made = new PersonRow { Template = this, Card = card, FaceHost = faceHost, Face = face, Name = name, Line = line, Chip = chip };
        chip.Button.Clicked += (_, _) =>
        {
            if (made.Item is SettingsPerson { Interactable: true, Press: { } press })
                press();
        };
        return made;
    }

    private sealed class PersonRow : ListingRow
    {
        public required SettingsPersonTemplate Template;
        public required CardRow Card;
        public required Slot FaceHost;
        public required QuickFace? Face;
        public required Text Name;
        public required Text Line;
        public required SettingsChip Chip;

        public override void Bind(ListingItem item)
        {
            if (item is not SettingsPerson person)
                return;
            float left = SettingsMetrics.RowInset + (Template.Room.IndentOf?.Invoke(item) ?? 0f);
            float button = Template.ButtonWidth(person);
            SettingsUI.SetOffsets(SettingsUI.Rect(FaceHost), new float2(left, -FaceSize * 0.5f), new float2(left + FaceSize, FaceSize * 0.5f));
            Face?.Bind(person.UserId, person.Label, person.AvatarHash, person.Moving, null);

            float words = left + FaceSize + FaceGap, end = -(SettingsMetrics.RowInset + button + ButtonGap);
            bool lined = person.Line.Length > 0;
            float nameTop = lined ? (NameHeight + LineHeight) * 0.5f : NameHeight * 0.5f;
            SettingsUI.SetOffsets(SettingsUI.Rect(Name.Slot), new float2(words, nameTop - NameHeight), new float2(end, nameTop));
            ListingStyle.SetText(Name, person.Label);
            ListingStyle.SetTextColor(Name, person.NameTint);
            ListingStyle.SetActive(Line.Slot, lined);
            if (lined)
            {
                SettingsUI.SetOffsets(SettingsUI.Rect(Line.Slot), new float2(words, nameTop - NameHeight - LineHeight), new float2(end, nameTop - NameHeight));
                ListingStyle.SetText(Line, person.Line);
            }

            SettingsUI.SetOffsets(SettingsUI.Rect(Chip.Slot), new float2(-(SettingsMetrics.RowInset + button), -ButtonHeight * 0.5f),
                new float2(-SettingsMetrics.RowInset, ButtonHeight * 0.5f));
            ListingStyle.SetActive(Chip.Slot, person.Press != null);
            ListingStyle.SetText(Chip.Text, person.Word.Resolve());
            Chip.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim, person.Interactable ? DashTheme.Text : DashTheme.TextMuted);
            Chip.SetInteractable(person.Interactable);
            SettingsUI.SetCard(Card, BigPaint.Card, BigPaint.CardRim);
        }

        public override void Unbind() => Face?.Clear();
    }
}
