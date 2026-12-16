// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// ONE GROUP IN THE LIST
internal sealed class GroupRowTemplate : ListingRowTemplate
{
    private const float MarkLeft = 10f;
    private const float TextLeft = MarkLeft + GroupMetrics.RowMark + 12f;
    private const float ChipMax = 104f;
    private const float AnswerHeight = 26f;

    private readonly SettingsFonts _fonts;
    private readonly GroupsRelay _relay;
    private readonly PeoplePictureCache _pictures;

    public GroupRowTemplate(SettingsFonts fonts, GroupsRelay relay, PeoplePictureCache pictures)
    {
        _fonts = fonts;
        _relay = relay;
        _pictures = pictures;
    }

    public override float Height => GroupMetrics.RowHeight;
    public override float HeightFor(ListingItem item) => item is GroupRowItem { Invite: true } ? GroupMetrics.InviteRowHeight : Height;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var background = SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var open = row.AttachComponent<Button>();

        float half = GroupMetrics.RowMark * 0.5f;
        var markHost = SettingsUI.Child(row, "Mark", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(MarkLeft, -half), new float2(MarkLeft + GroupMetrics.RowMark, half));
        var mark = GroupMark.Build(markHost, _fonts.Strong, DashTheme.RadiusControl, DashTheme.FontSmall);

        var name = SettingsUI.Label(row, "Name", _fonts.Medium, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(1f, 1f), new float2(TextLeft, -29f), new float2(-12f, -8f));
        var line = SettingsUI.Label(row, "Line", _fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Left, new float2(0f, 0f), new float2(1f, 0f), new float2(TextLeft, 8f), new float2(-12f, 27f), shrinkToFit: true);

        var chip = SettingsUI.Child(row, "Chip", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(10f + ChipMax), -11f), new float2(-10f, 11f));
        var chipPanel = SettingsUI.Panel(chip, DashTheme.Field, color.Transparent, DashTheme.RadiusChip);
        var chipText = SettingsUI.FillLabel(chip, "Text", _fonts.Medium, DashTheme.FontLabel, DashTheme.TextDim,
            TextHorizontalAlignment.Center, true);
        chip.ActiveSelf.Value = false;

        var decline = SettingsChip.Build(Answer(row, "Decline", 10f), _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        var accept = SettingsChip.Build(Answer(row, "Accept", 10f + GroupMetrics.InvitePill + 5f), _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        decline.Slot.ActiveSelf.Value = false;
        accept.Slot.ActiveSelf.Value = false;

        var listingRow = new GroupListRow
        {
            Background = background,
            Mark = mark,
            Name = name,
            NameRect = SettingsUI.Rect(name.Slot),
            Line = line,
            LineRect = SettingsUI.Rect(line.Slot),
            Chip = chip,
            ChipPanel = chipPanel,
            ChipText = chipText,
            Accept = accept,
            Decline = decline,
            Pictures = _pictures,
        };
        _relay.Register(open, listingRow, 0);
        _relay.Register(accept.Button, listingRow, 1);
        _relay.Register(decline.Button, listingRow, 2);
        return listingRow;
    }

    private static Slot Answer(Slot row, string name, float right)
        => SettingsUI.Child(row, name, new float2(1f, 0f), new float2(1f, 0f),
            new float2(-(right + GroupMetrics.InvitePill), 9f), new float2(-right, 9f + AnswerHeight));

    private sealed class GroupListRow : ListingRow
    {
        public required RoundedPanel Background;
        public required GroupMark Mark;
        public required Text Name;
        public required RectTransform NameRect;
        public required Text Line;
        public required RectTransform LineRect;
        public required Slot Chip;
        public required RoundedPanel ChipPanel;
        public required Text ChipText;
        public required SettingsChip Accept;
        public required SettingsChip Decline;
        public required PeoplePictureCache Pictures;

        public override void Bind(ListingItem item)
        {
            if (item is not GroupRowItem group)
                return;
            bool shown = group.IsShown?.Invoke(group.GroupId) ?? false;
            if (shown)
                SettingsUI.SetPaint(Background, BigPaint.On(GroupsScreen.Hue), BigPaint.OnRim(GroupsScreen.Hue));
            else
                SettingsUI.SetPaint(Background, BigPaint.Card, group.Invite ? group.Tint.WithAlpha(0.45f) : BigPaint.CardRim);

            Mark.Bind(Pictures, group.IconHash, group.GroupTag, group.Name, group.Tint);
            ListingStyle.SetText(Name, group.Name);
            ListingStyle.SetTextColor(Name, group.Ink);
            ListingStyle.SetText(Line, group.Line);

            PeopleShow.Set(Accept.Slot, group.Invite);
            PeopleShow.Set(Decline.Slot, group.Invite);
            if (group.Invite)
            {
                GroupBand.PaintAction(Accept, GroupsLocale.Accept.Resolve(), true, false, true);
                GroupBand.PaintAction(Decline, GroupsLocale.Decline.Resolve(), true, false, false);
            }

            bool chip = !group.Invite && group.Chip.Length > 0;
            PeopleShow.Set(Chip, chip);
            float chipWidth = System.Math.Clamp(PeopleTag.Width(group.Chip), 44f, ChipMax);
            if (chip)
            {
                ListingStyle.SetText(ChipText, group.Chip);
                SettingsUI.SetFill(ChipPanel, group.ChipTint.WithAlpha(0.2f));
                ListingStyle.SetTextColor(ChipText, Lift(group.ChipTint));
                SettingsUI.SetOffsets(SettingsUI.Rect(Chip), new float2(-(10f + chipWidth), -11f), new float2(-10f, 11f));
            }
            if (group.Invite)
            {
                SettingsUI.SetOffsets(NameRect, new float2(TextLeft, -31f), new float2(-12f, -10f));
                SettingsUI.SetOffsets(LineRect, new float2(TextLeft, 12f), new float2(-(10f + 2f * GroupMetrics.InvitePill + 5f + 6f), 31f));
                return;
            }
            float right = chip ? 10f + chipWidth + 8f : 12f;
            SettingsUI.SetOffsets(NameRect, new float2(TextLeft, -29f), new float2(-right, -8f));
            SettingsUI.SetOffsets(LineRect, new float2(TextLeft, 8f), new float2(-right, 27f));
        }

        private static color Lift(in color c)
            => new color(c.r + (1f - c.r) * 0.35f, c.g + (1f - c.g) * 0.35f, c.b + (1f - c.b) * 0.35f, 1f);
    }
}
