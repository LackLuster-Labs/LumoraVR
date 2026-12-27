// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

internal sealed class MarketLineTemplate : ListingRowTemplate
{
    private const float Pad = 12f;
    private const float Thumb = 56f;
    private const float ButtonGap = 8f;
    private const float NameTall = 20f;
    private const float LineTall = 16f;
    private const float ChipTall = 20f;
    // under this the buttons go below the words
    private const float StackUnder = 620f;
    // every button at least this wide, so the same action lines up down the list
    private const float LeastTool = 96f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public MarketLineTemplate(Dashboard dash, SettingsFonts fonts)
    {
        _dash = dash;
        _fonts = fonts;
    }

    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private float Width => Fit.Measured ? Fit.Width : 800f;

    private bool Stacked => Width < StackUnder;

    private static float ButtonsWidth(MarketLine line)
    {
        float wide = 0f;
        for (int i = 0; i < line.Buttons.Count; i++)
            wide += ButtonWidth(line, i) + ButtonGap;
        return wide;
    }

    private static float WordWidth(in LocaleText word) => System.MathF.Ceiling(11f + 15f + 8f + BigAction.Letters(word.Resolve()) + 11f);

    private static float ButtonWidth(MarketLine line, int index)
    {
        float wide = System.MathF.Max(LeastTool, WordWidth(line.Buttons[index].Word));
        return line.OtherWord.TryGetValue(index, out var other) ? System.MathF.Max(wide, WordWidth(other)) : wide;
    }

    private float Left(MarketLine line) => Pad + (line.Picture != null ? Thumb + 14f : 0f);

    private float WordsRight(MarketLine line) => Pad + (Stacked ? 0f : ButtonsWidth(line));

    private int Lines(MarketLine line)
        => System.Math.Max(1, Fit.MeasureLines(_fonts.Body, line.Detail, DashTheme.FontSmall, Width - Left(line) - WordsRight(line)));

    private int NoteLines(MarketLine line)
        => line.Note.Length == 0 ? 0 : System.Math.Max(1, Fit.MeasureLines(_fonts.Body, line.Note, DashTheme.FontSmall, Width - Left(line) - WordsRight(line)));

    private float Words(MarketLine line) => NameTall + 4f + Lines(line) * LineTall + (line.Note.Length > 0 ? 3f + NoteLines(line) * LineTall : 0f);

    private float Body(MarketLine line) => System.MathF.Max(line.Picture != null ? Thumb : 0f, Words(line));

    public override float HeightFor(ListingItem item)
    {
        if (item is not MarketLine line)
            return 72f;
        return Pad * 2f + Body(line) + (Stacked && line.Buttons.Count > 0 ? ButtonGap + BigTool.Height : 0f);
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        row.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(row, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
        var corner = new float2(0f, 1f);
        var hit = SettingsUI.Child(row, "Open", corner, corner, float2.Zero, float2.Zero);
        var press = hit.AttachComponent<RoundedButton>();
        press.CornerRadius.Value = SettingsMetrics.CardRadius;
        var picture = new SocialPicture(_dash, SettingsUI.Child(row, "Picture", corner, corner, float2.Zero, float2.Zero), 9f);
        var name = SettingsUI.Label(row, "Name", _fonts.Strong, 15f, DashTheme.Text, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
        var chip = SettingsUI.Child(row, "Chip", corner, corner, float2.Zero, float2.Zero);
        chip.AttachComponent<DrawBatchRoot>();
        var chipPlate = SettingsUI.Panel(chip, DashTheme.Field, color.Transparent, ChipTall * 0.5f);
        var chipWord = SettingsUI.FillLabel(chip, "Word", _fonts.Medium, DashTheme.FontLabel, DashTheme.TextDim);
        var also = SettingsUI.Child(row, "Also", corner, corner, float2.Zero, float2.Zero);
        also.AttachComponent<DrawBatchRoot>();
        var alsoPlate = SettingsUI.Panel(also, DashTheme.Field, color.Transparent, ChipTall * 0.5f);
        var alsoWord = SettingsUI.FillLabel(also, "Word", _fonts.Medium, DashTheme.FontLabel, DashTheme.TextDim);
        var facts = SettingsUI.Label(row, "Facts", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
        facts.WordWrap.Value = true;
        facts.VerticalAlignment.Value = TextVerticalAlignment.Top;
        var note = SettingsUI.Label(row, "Note", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
        note.WordWrap.Value = true;
        note.VerticalAlignment.Value = TextVerticalAlignment.Top;
        name.HitTarget.Value = chipWord.HitTarget.Value = alsoWord.HitTarget.Value = facts.HitTarget.Value = note.HitTarget.Value = false;
        var built = new LineRow
        {
            Owner = this, Host = row, Plate = plate, Hit = hit, Picture = picture, Name = name, Chip = chip, ChipPlate = chipPlate, ChipWord = chipWord,
            AlsoChip = also, AlsoPlate = alsoPlate, AlsoWord = alsoWord, Facts = facts, Note = note,
        };
        press.Clicked += (_, _) => (built.Item as MarketLine)?.Open?.Invoke();
        press.HoverEntered += _ => built.Hover(true);
        press.HoverExited += _ => built.Hover(false);
        return built;
    }

    internal sealed class LineRow : ListingRow
    {
        public required MarketLineTemplate Owner;
        public required Slot Host;
        public required RoundedPanel Plate;
        public required Slot Hit;
        public required Slot AlsoChip;
        public required RoundedPanel AlsoPlate;
        public required Text AlsoWord;
        public required Text Note;
        public required SocialPicture Picture;
        public required Text Name;
        public required Slot Chip;
        public required RoundedPanel ChipPlate;
        public required Text ChipWord;
        public required Text Facts;
        private readonly List<BigTool> _tools = new();
        private readonly List<string> _toolIcons = new();

        public IReadOnlyList<BigTool> Tools => _tools;

        public void Hover(bool over)
        {
            bool opens = Item is MarketLine { Open: not null };
            SettingsUI.SetPaint(Plate, over && opens ? BigPaint.CardHover : BigPaint.Card, over && opens ? BigPaint.SoftRim(MarketSheet.Hue) : BigPaint.CardRim);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not MarketLine line)
                return;
            float width = Owner.Width, left = Owner.Left(line), right = Owner.WordsRight(line);
            float body = Owner.Body(line);
            bool hasPicture = line.Picture != null;
            ListingStyle.SetActive(Picture.Slot, hasPicture);
            if (hasPicture)
            {
                SettingsUI.Place(Picture.Slot, Pad, Pad + (body - Thumb) * 0.5f, Thumb, Thumb);
                Picture.Bind(new QuickWorldEntry { Key = item.Key, Name = line.Label, PictureHash = line.Picture, Icon = line.Icon }, line.Label, line.Icon);
            }
            int lines = Owner.Lines(line);
            float words = Owner.Words(line);
            float top = Pad + (body - words) * 0.5f;
            ListingStyle.SetText(Name, line.Label);
            float nameRoom = width - left - right;
            bool chip = line.Chip.Length > 0;
            float chipWide = chip ? System.MathF.Ceiling(BigAction.Letters(line.Chip) * 0.92f + 20f) : 0f;
            float alsoWide = line.Also.Length > 0 ? System.MathF.Ceiling(BigAction.Letters(line.Also) * 0.92f + 20f) : 0f;
            float chipsWide = (chip ? chipWide + 10f : 0f) + (alsoWide > 0f ? alsoWide + (chip ? 6f : 10f) : 0f);
            float nameWide = System.MathF.Min(nameRoom - chipsWide, Owner.Fit.MeasureWidth(Owner._fonts.Strong, line.Label, 15f) + 6f);
            SettingsUI.Place(Name.Slot, left, top, nameWide, NameTall);
            ListingStyle.SetActive(Chip, chip);
            if (chip)
            {
                SettingsUI.Place(Chip, left + nameWide + 10f, top, chipWide, ChipTall);
                SettingsUI.SetPaint(ChipPlate, BigPaint.Mix(DashTheme.Panel, line.ChipInk, 0.2f), BigPaint.Mix(DashTheme.Panel, line.ChipInk, 0.5f));
                ListingStyle.SetText(ChipWord, line.Chip);
                ListingStyle.SetTextColor(ChipWord, BigPaint.Mix(line.ChipInk, DashTheme.Text, 0.25f));
            }
            bool also = line.Also.Length > 0;
            ListingStyle.SetActive(AlsoChip, also);
            if (also)
            {
                SettingsUI.Place(AlsoChip, left + nameWide + 10f + (chip ? chipWide + 6f : 0f), top, alsoWide, ChipTall);
                SettingsUI.SetPaint(AlsoPlate, BigPaint.Mix(DashTheme.Panel, line.AlsoInk, 0.2f), BigPaint.Mix(DashTheme.Panel, line.AlsoInk, 0.5f));
                ListingStyle.SetText(AlsoWord, line.Also);
                ListingStyle.SetTextColor(AlsoWord, BigPaint.Mix(line.AlsoInk, DashTheme.Text, 0.25f));
            }
            ListingStyle.SetText(Facts, line.Detail);
            SettingsUI.Place(Facts.Slot, left, top + NameTall + 4f, nameRoom, lines * LineTall);
            bool noted = line.Note.Length > 0;
            ListingStyle.SetActive(Note.Slot, noted);
            if (noted)
            {
                int noteLines = Owner.NoteLines(line);
                ListingStyle.SetText(Note, line.Note);
                ListingStyle.SetTextColor(Note, line.NoteInk);
                SettingsUI.Place(Note.Slot, left, top + NameTall + 4f + lines * LineTall + 3f, nameRoom, noteLines * LineTall);
            }
            ListingStyle.SetActive(Hit, line.Open != null);
            if (line.Open != null)
                SettingsUI.Place(Hit, 0f, 0f, width - right + Pad * 0.5f, Owner.Stacked ? Pad * 2f + body : Owner.HeightFor(line));
            for (int i = 0; i < line.Buttons.Count; i++)
            {
                if (i < _tools.Count && _toolIcons[i] == line.Buttons[i].Icon)
                    continue;
                int index = i;
                var tool = new BigTool(Owner._dash, Host, line.Buttons[i].Icon, line.Buttons[i].Word, MarketSheet.Hue, () =>
                {
                    if (Item is MarketLine now && index < now.Buttons.Count)
                        now.Buttons[index].Press();
                });
                // rows are reused as the list scrolls and a tool can't swap its glyph, so a different one is made again
                if (i < _tools.Count)
                {
                    _tools[i].Slot.Destroy();
                    _tools[i] = tool;
                    _toolIcons[i] = line.Buttons[i].Icon;
                }
                else
                {
                    _tools.Add(tool);
                    _toolIcons.Add(line.Buttons[i].Icon);
                }
            }
            bool stacked = Owner.Stacked;
            float tall = Owner.HeightFor(line), at = Pad;
            for (int i = _tools.Count - 1; i >= 0; i--)
            {
                bool on = i < line.Buttons.Count;
                ListingStyle.SetActive(_tools[i].Slot, on);
                if (!on)
                    continue;
                _tools[i].Set(line.Buttons[i].Word);
                float y = stacked ? Pad + body + ButtonGap : (tall - BigTool.Height) * 0.5f;
                float wide = System.MathF.Max(ButtonWidth(line, i), _tools[i].Place(at, y, false));
                SettingsUI.SetOffsets(SettingsUI.Rect(_tools[i].Slot), new float2(-(at + wide), -(y + BigTool.Height)), new float2(-at, -y));
                at += wide + ButtonGap;
            }
        }

        public override void Unbind()
        {
        }
    }
}
