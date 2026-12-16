// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class PeopleNoteTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public PeopleNoteTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => PeopleMetrics.NoteHeight;
    public override float HeightFor(ListingItem item) => item is PeopleNoteItem note ? note.Height : Height;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var text = SettingsUI.Label(row, "Note", _fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(SettingsMetrics.RowInset, 0f), new float2(-SettingsMetrics.RowInset, 0f));
        return new NoteRow { Text = text };
    }

    private sealed class NoteRow : ListingRow
    {
        public required Text Text;

        public override void Bind(ListingItem item)
        {
            var note = item as PeopleNoteItem;
            ListingStyle.SetText(Text, item.Label);
            ListingStyle.SetTextColor(Text, note?.Tint ?? DashTheme.TextMuted);
            bool wrap = note?.Wrap ?? false;
            if (Text.WordWrap.Value != wrap)
                Text.WordWrap.Value = wrap;
            var align = note is { Centered: true } ? TextHorizontalAlignment.Center : TextHorizontalAlignment.Left;
            if (Text.HorizontalAlignment.Value != align)
                Text.HorizontalAlignment.Value = align;
        }
    }
}

internal sealed class PeopleLinkTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;
    private readonly PeopleRelay _relay;

    public PeopleLinkTemplate(SettingsFonts fonts, PeopleRelay relay)
    {
        _fonts = fonts;
        _relay = relay;
    }

    public override float Height => PeopleMetrics.LinkRowHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var background = SettingsUI.Panel(row, DashTheme.Field.WithAlpha(0.7f), DashTheme.Outline, DashTheme.RadiusControl);
        var open = row.AttachComponent<Button>();
        var label = SettingsUI.Label(row, "Label", _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(SettingsMetrics.RowInset, 0f), new float2(-120f, 0f));
        var count = SettingsUI.Child(row, "Count", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-110f, -11f), new float2(-28f, 11f));
        var countPanel = SettingsUI.Panel(count, DashTheme.Accent, color.Transparent, 11f);
        var countText = SettingsUI.FillLabel(count, "Text", _fonts.Strong, DashTheme.FontLabel, DashTheme.OnAccent,
            TextHorizontalAlignment.Center, true);
        SettingsUI.Label(row, "Arrow", _fonts.Medium, DashTheme.FontHeading, DashTheme.TextMuted,
            TextHorizontalAlignment.Center, new float2(1f, 0f), new float2(1f, 1f), new float2(-24f, 0f), new float2(-8f, 0f))
            .Content.Value = "›";
        var listingRow = new LinkRow { Background = background, Label = label, Count = count, CountPanel = countPanel, CountText = countText };
        _relay.Register(open, listingRow, 0);
        return listingRow;
    }

    private sealed class LinkRow : ListingRow
    {
        public required RoundedPanel Background;
        public required Text Label;
        public required Slot Count;
        public required RoundedPanel CountPanel;
        public required Text CountText;

        public override void Bind(ListingItem item)
        {
            var link = item as PeopleLinkItem;
            ListingStyle.SetText(Label, item.Label);
            bool hasCount = link != null && link.Count.Length > 0;
            PeopleShow.Set(Count, hasCount);
            if (!hasCount)
                return;
            ListingStyle.SetText(CountText, link!.Count);
            SettingsUI.SetFill(CountPanel, link.Lit ? DashTheme.Accent : DashTheme.Surface);
            ListingStyle.SetTextColor(CountText, link.Lit ? DashTheme.OnAccent : DashTheme.TextDim);
        }
    }
}

// height is computed when the item is made, from the pane width
internal sealed class PeopleProseTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public PeopleProseTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => 40f;
    public override float HeightFor(ListingItem item) => item is PeopleProseItem prose ? prose.Height : Height;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var background = SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusCard);
        var text = SettingsUI.Label(row, "Text", _fonts.Body, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(14f, 10f), new float2(-14f, -10f));
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.RichText.Value = false;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return new ProseRow { Background = background, Text = text };
    }

    private sealed class ProseRow : ListingRow
    {
        public required RoundedPanel Background;
        public required Text Text;

        public override void Bind(ListingItem item)
        {
            if (item is not PeopleProseItem prose)
                return;
            if (Text.RichText.Value != prose.Rich)
                Text.RichText.Value = prose.Rich;
            ListingStyle.SetText(Text, prose.Text);
            ListingStyle.SetTextColor(Text, prose.Muted ? DashTheme.TextMuted : DashTheme.Text);
        }
    }
}

internal sealed class PeopleFactTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public PeopleFactTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => PeopleMetrics.FactHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var label = SettingsUI.Label(row, "Label", _fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Left, float2.Zero, new float2(0.36f, 1f), new float2(SettingsMetrics.RowInset, 0f), new float2(-8f, 0f));
        var value = SettingsUI.Label(row, "Value", _fonts.Body, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0.36f, 0f), float2.One, float2.Zero, new float2(-SettingsMetrics.RowInset, 0f));
        SettingsUI.Divider(row, "Rule");
        return new FactRow { Label = label, Value = value };
    }

    private sealed class FactRow : ListingRow
    {
        public required Text Label;
        public required Text Value;

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Label, item.Label);
            ListingStyle.SetText(Value, (item as PeopleFactItem)?.Value ?? string.Empty);
        }
    }
}

// A ROW OF PILLS
internal sealed class PeopleActionsTemplate : ListingRowTemplate
{
    private const int MaxButtons = 4;

    private readonly SettingsFonts _fonts;
    private readonly PeopleRelay _relay;

    public PeopleActionsTemplate(SettingsFonts fonts, PeopleRelay relay)
    {
        _fonts = fonts;
        _relay = relay;
    }

    public override float Height => PeopleMetrics.ActionsHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var listingRow = new ActionsRow();
        for (int i = 0; i < MaxButtons; i++)
        {
            var host = GroupBand.Left(row, "Action", 0f, PeopleMetrics.ActionWidth, PeopleMetrics.ActionHeight);
            var chip = SettingsChip.Build(host, _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
            host.ActiveSelf.Value = false;
            _relay.Register(chip.Button, listingRow, i);
            listingRow.Chips.Add(chip);
        }
        return listingRow;
    }

    private sealed class ActionsRow : ListingRow
    {
        public readonly System.Collections.Generic.List<SettingsChip> Chips = new();

        public override void Bind(ListingItem item)
        {
            var actions = item as PeopleActionsItem;
            int count = actions?.Buttons.Count ?? 0;
            float cursor = 0f;
            for (int i = 0; i < Chips.Count; i++)
            {
                bool used = i < count;
                PeopleShow.Set(Chips[i].Slot, used);
                if (!used)
                    continue;
                var entry = actions!.Buttons[i];
                SettingsUI.SetOffsets(SettingsUI.Rect(Chips[i].Slot), new float2(cursor, -PeopleMetrics.ActionHeight * 0.5f),
                    new float2(cursor + entry.Width, PeopleMetrics.ActionHeight * 0.5f));
                cursor += entry.Width + PeopleMetrics.PillGap;
                GroupBand.PaintAction(Chips[i], entry.Label, true, entry.Danger, entry.Lit);
            }
        }
    }
}
