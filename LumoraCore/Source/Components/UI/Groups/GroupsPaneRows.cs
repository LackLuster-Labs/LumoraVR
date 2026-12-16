// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal abstract class GroupCardTemplate : ListingRowTemplate
{
    protected const float Edge = SettingsMetrics.RowInset;
    protected const float Gap = 8f;
    protected const float ButtonHeight = 32f;
    protected const float FaceSize = 36f;
    protected const float FaceLeft = 12f;
    protected const float WordsLeft = FaceLeft + FaceSize + 12f;
    private const float IconWidth = 40f;

    protected readonly GroupsScreen Screen;
    protected readonly SettingsFonts Fonts;
    protected readonly SettingsRowFit Fit;

    protected GroupCardTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit)
    {
        Screen = screen;
        Fonts = fonts;
        Fit = fit;
    }

    public override bool Joined => true;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    protected float Width => Fit.Measured ? Fit.Width : 620f;

    protected static Slot Part(Slot row, string name) => SettingsUI.Child(row, name, float2.Zero, float2.Zero, float2.Zero, float2.Zero);

    protected static Text Words(Slot row, string name, IAssetProvider<FontSet>? font, float size, in color ink)
    {
        var text = SettingsUI.Label(row, name, font, size, ink, TextHorizontalAlignment.Left, float2.Zero, float2.Zero, float2.Zero, float2.Zero).Shrinks();
        text.HitTarget.Value = false;
        return text;
    }

    protected static void Wraps(Text text)
    {
        text.AutoSizeHorizontal.Value = false;
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
    }

    protected BigAction Press(Slot row, string name, string icon, BigAction.Look look, Action press)
        => new(Screen.Dash!, Part(row, name), icon, name, look == BigAction.Look.Danger ? DashTheme.Negative : GroupsScreen.Hue, look, press);

    // short of room the buttons drop to their pictures and the word goes in the tip
    protected static float Beside(BigAction button, bool shown, string word, bool small, float width, float right, float top)
    {
        ListingStyle.SetActive(button.Slot, shown);
        if (!shown)
            return right;
        button.Set(small ? string.Empty : word);
        string tip = small ? word : string.Empty;
        if (button.Button.Tip.Value != tip)
            button.Button.Tip.Value = tip;
        float wide = small ? IconWidth : BigAction.WidthFor(word);
        SettingsUI.Place(button.Slot, width - right - wide, top, wide, ButtonHeight);
        return right + wide + Gap;
    }

    protected static void Name(Text name, string words, float left, float top, float room)
    {
        ListingStyle.SetText(name, words);
        SettingsUI.Place(name.Slot, left, top, MathF.Max(40f, MathF.Min(room, BigAction.Letters(words) * 1.15f + 10f)), 20f);
    }
}

internal sealed class GroupMemberTemplate : GroupCardTemplate
{
    private const float RowHeight = 56f;
    private const float Band = 36f;
    private const float FieldWidth = 136f;
    private const float UsedWidth = 112f;
    private const float ValueWidth = 78f;
    private const float WordsLeast = 200f;

    private readonly GroupFaces _faces;

    public GroupMemberTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit, GroupFaces faces) : base(screen, fonts, fit) => _faces = faces;

    public override float Height => RowHeight;

    // when they would squeeze the name the field and the buttons go under it
    private bool Under(GroupMemberItem member)
    {
        if (!member.HasControls)
            return false;
        float taken = WordsLeft + Edge + (member.Options.Count > 0 ? FieldWidth + 12f : 0f);
        if (member.ShowBan)
            taken += BigAction.WidthFor(GroupsLocale.Ban.Resolve()) + Gap;
        if (member.ShowKick)
            taken += BigAction.WidthFor(GroupsLocale.Kick.Resolve()) + Gap;
        if (member.ShowMakeOwner)
            taken += BigAction.WidthFor(GroupsLocale.MakeOwner.Resolve()) + Gap;
        return Width - taken < WordsLeast;
    }

    public override float HeightFor(ListingItem item)
        => item is GroupMemberItem member ? RowHeight + (Under(member) ? Band + 4f : 0f) + (member.ShowStorage ? Band : 0f) : RowHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new MemberRow(this, builder, row);

    internal sealed class MemberRow : ListingRow
    {
        private readonly GroupMemberTemplate _owner;
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly Text _line;
        private readonly ProfileLink _link;
        private readonly Slot _tag;
        private readonly RoundedPanel _tagPanel;
        private readonly Text _tagText;
        private readonly Slot _storage;
        private readonly Text _used;
        private readonly Slider _bar;
        private readonly Text _value;

        public SettingsDropButton Role { get; }
        public BigAction Kick { get; }
        public BigAction Ban { get; }
        public BigAction Owner { get; }
        public Slider Slice => _bar;
        public string NameShown => _name.Content.Value;

        public MemberRow(GroupMemberTemplate owner, UIBuilder builder, Slot row)
        {
            _owner = owner;
            var fonts = owner.Fonts;
            SettingsUI.Card(row);
            _face = new QuickFace(owner.Screen.Dash!, Part(row, "Face"), FaceSize, dot: false, behind: BigPaint.Card);
            SettingsUI.Place(_face.Slot, FaceLeft, (RowHeight - FaceSize) * 0.5f, FaceSize, FaceSize);
            _name = Words(row, "Name", fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
            _name.HitTarget.Value = true;
            _link = ProfileLink.On(_name);
            _link.Add(_face.Slot);
            _line = Words(row, "Line", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            _tag = Part(row, "Tag");
            _tagPanel = SettingsUI.Panel(_tag, DashTheme.Field, color.Transparent, DashTheme.RadiusChip);
            _tagText = SettingsUI.FillLabel(_tag, "Text", fonts.Medium, BigWords.Least, DashTheme.TextDim);

            Role = SettingsDropButton.Build(Part(row, "Role"), fonts.Medium, () =>
            {
                if (Item is GroupMemberItem { Options.Count: > 0 } member)
                    SettingsDropButton.Open(View, Slot, member);
            });
            Kick = owner.Press(row, "Kick", "leave", BigAction.Look.Danger, () => Act(GroupAction.Kick));
            Ban = owner.Press(row, "Ban", "lock", BigAction.Look.Danger, () => Act(GroupAction.Ban));
            Owner = owner.Press(row, "Owner", "star", BigAction.Look.Plain, () => Act(GroupAction.MakeOwner));

            _storage = Part(row, "Storage");
            _used = Words(_storage, "Used", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            SettingsUI.Place(_used.Slot, 0f, 4f, UsedWidth, 20f);
            var sliderHost = SettingsUI.Child(_storage, "Slice", float2.Zero, float2.One, new float2(UsedWidth + Gap, 2f), new float2(-(ValueWidth + Gap), -2f));
            builder.PushStyle();
            builder.ForegroundColor(GroupsScreen.Hue);
            builder.DescendInto(sliderHost);
            _bar = builder.Slider(0f, 0f, 1f, null, DashTheme.Field);
            builder.Ascend();
            builder.PopStyle();
            var rect = SettingsUI.Rect(_bar.Slot);
            SettingsUI.SetAnchors(rect, float2.Zero, float2.One);
            SettingsUI.SetOffsets(rect, float2.Zero, float2.Zero);
            // drag only moves the number, the call waits for release so a full drag is one request -xlinka
            _bar.ValueChanged += (_, raw) =>
            {
                if (Item is GroupMemberItem { ShowStorage: true } member)
                    owner.Screen.PreviewStorage(member.UserId, raw);
            };
            _bar.Released += _ =>
            {
                if (Item is GroupMemberItem { ShowStorage: true } member)
                    owner.Screen.CommitStorage(member.UserId, _bar.Value.Value);
            };
            _value = SettingsUI.Label(_storage, "SliceValue", fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim,
                TextHorizontalAlignment.Right, new float2(1f, 0f), float2.One, new float2(-ValueWidth, 0f), float2.Zero);
        }

        private void Act(GroupAction action)
        {
            if (Item is GroupMemberItem member)
                _owner.Screen.Dispatch(action, string.Empty, member.UserId);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupMemberItem member)
                return;
            var look = _owner._faces.Of(member.UserId, member.AvatarHash, member.Animated);
            _face.Bind(member.UserId, member.Name, look.Hash, look.Animated, null);
            _link.Bind(member.UserId, DashTheme.Text);

            float width = _owner.Width;
            bool under = _owner.Under(member);
            float top = under ? RowHeight : (RowHeight - ButtonHeight) * 0.5f;
            float right = Edge;
            right = Beside(Ban, member.ShowBan, GroupsLocale.Ban.Resolve(), false, width, right, top);
            right = Beside(Kick, member.ShowKick, GroupsLocale.Kick.Resolve(), false, width, right, top);
            // short of room this one may shrink to its star, kick and ban always keep the word
            string owner = GroupsLocale.MakeOwner.Resolve();
            bool small = under && width - right - BigAction.WidthFor(owner) < WordsLeft + (member.Options.Count > 0 ? FieldWidth + Gap : 0f);
            right = Beside(Owner, member.ShowMakeOwner, owner, small, width, right, top);

            bool picks = member.Options.Count > 0;
            ListingStyle.SetActive(Role.Slot, picks);
            if (picks)
            {
                SettingsUI.Place(Role.Slot, under ? WordsLeft : width - right - FieldWidth, top - 1f, FieldWidth, SettingsMetrics.ControlHeight);
                Role.Show(member);
                right += FieldWidth + 12f;
            }
            if (under)
                right = Edge;

            bool tag = !picks && member.Role.Length > 0;
            ListingStyle.SetActive(_tag, tag);
            if (tag)
            {
                var tint = GroupsFormat.RoleTint(member.Role);
                string role = GroupsLocale.Role(member.Role);
                float wide = MathF.Max(56f, BigAction.Letters(role) + 18f);
                SettingsUI.Place(_tag, width - right - wide, (RowHeight - 22f) * 0.5f, wide, 22f);
                SettingsUI.SetFill(_tagPanel, BigPaint.Soft(tint));
                ListingStyle.SetText(_tagText, role);
                ListingStyle.SetTextColor(_tagText, color.Lerp(tint, DashTheme.Text, 0.35f));
                right += wide + 12f;
            }

            float room = MathF.Max(60f, width - right - WordsLeft);
            bool lined = member.Line.Length > 0;
            Name(_name, member.IsSelf ? member.Name + "  (" + GroupsLocale.You.Resolve() + ")" : member.Name, WordsLeft, lined ? 9f : (RowHeight - 20f) * 0.5f, room);
            ListingStyle.SetActive(_line.Slot, lined);
            ListingStyle.SetText(_line, member.Line);
            SettingsUI.Place(_line.Slot, WordsLeft, 30f, room, 17f);

            ListingStyle.SetActive(_storage, member.ShowStorage);
            if (!member.ShowStorage)
                return;
            SettingsUI.Place(_storage, WordsLeft, RowHeight + (under ? Band + 4f : 0f) - 4f, width - WordsLeft - Edge, 28f);
            long pending = member.PendingSlice?.Invoke(member.UserId) ?? member.Allocated;
            float max = MathF.Max(1f, member.SliderMax);
            ListingStyle.SetSlider(_bar, 0f, max, System.Math.Clamp(pending, 0L, member.SliderMax));
            ListingStyle.SetText(_value, GroupsFormat.Bytes(pending));
            ListingStyle.SetText(_used, GroupsLocale.Used(GroupsFormat.Bytes(member.UsedBytes)).Resolve());
        }

        public override void Unbind() => _face.Clear();
    }
}

// a join request, an invite or a ban
internal sealed class GroupPersonTemplate : GroupCardTemplate
{
    private const float RowHeight = 54f;
    private const float NarrowUnder = 480f;

    private readonly GroupFaces _faces;

    public GroupPersonTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit, GroupFaces faces) : base(screen, fonts, fit) => _faces = faces;

    public override float Height => RowHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new PersonRow(this, row);

    private static string IconOf(GroupAction action) => action is GroupAction.Approve or GroupAction.Unban ? "check" : "close";

    internal sealed class PersonRow : ListingRow
    {
        private readonly GroupPersonTemplate _owner;
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly Text _note;
        private readonly ProfileLink _link;

        public BigAction First { get; }
        public BigAction Second { get; }

        public PersonRow(GroupPersonTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            _face = new QuickFace(owner.Screen.Dash!, Part(row, "Face"), FaceSize, dot: false, behind: BigPaint.Card);
            SettingsUI.Place(_face.Slot, FaceLeft, (RowHeight - FaceSize) * 0.5f, FaceSize, FaceSize);
            _name = Words(row, "Name", owner.Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
            _name.HitTarget.Value = true;
            _link = ProfileLink.On(_name);
            _link.Add(_face.Slot);
            _note = Words(row, "Note", owner.Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            First = owner.Press(row, "First", "check", BigAction.Look.Main, () => Act(first: true));
            Second = owner.Press(row, "Second", "close", BigAction.Look.Danger, () => Act(first: false));
        }

        private void Act(bool first)
        {
            if (Item is GroupPersonItem person)
                _owner.Screen.Dispatch(first ? person.Primary : person.Secondary, string.Empty, person.UserId);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupPersonItem person)
                return;
            var look = _owner._faces.Of(person.UserId, person.AvatarHash, person.Animated);
            _face.Bind(person.UserId, person.Name, look.Hash, look.Animated, null);
            _link.Bind(person.UserId, DashTheme.Text);

            float width = _owner.Width, right = Edge;
            bool two = person.PrimaryLabel.Length > 0 && person.SecondaryLabel.Length > 0;
            bool small = two && width < NarrowUnder;
            const float top = (RowHeight - ButtonHeight) * 0.5f;
            First.Set(person.PrimaryLabel, IconOf(person.Primary), person.PrimaryDanger ? BigAction.Look.Danger : person.PrimaryLit ? BigAction.Look.Main : BigAction.Look.Plain);
            right = Beside(First, person.PrimaryLabel.Length > 0, person.PrimaryLabel, small, width, right, top);
            right = Beside(Second, person.SecondaryLabel.Length > 0, person.SecondaryLabel, small, width, right, top);

            float room = MathF.Max(60f, width - right - WordsLeft - 4f);
            bool noted = person.Note.Length > 0;
            Name(_name, person.Name, WordsLeft, noted ? 8f : (RowHeight - 20f) * 0.5f, room);
            ListingStyle.SetActive(_note.Slot, noted);
            ListingStyle.SetText(_note, person.Note);
            SettingsUI.Place(_note.Slot, WordsLeft, 29f, room, 17f);
        }

        public override void Unbind() => _face.Clear();
    }
}

internal sealed class GroupEventTemplate : GroupCardTemplate
{
    private const float RowHeight = 64f;
    private const float Tile = 46f;
    private const float TextLeft = FaceLeft + Tile + 12f;
    private const float NarrowUnder = 560f;

    public GroupEventTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => RowHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new EventRow(this, row);

    internal sealed class EventRow : ListingRow
    {
        private readonly GroupEventTemplate _owner;
        private readonly RoundedPanel _tile;
        private readonly Text _month;
        private readonly Text _day;
        private readonly Text _title;
        private readonly Text _meta;

        public BigAction Delete { get; }
        public BigAction Host { get; }
        public BigAction Live { get; }

        public EventRow(GroupEventTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            var tile = Part(row, "Date");
            SettingsUI.Place(tile, FaceLeft, (RowHeight - Tile) * 0.5f, Tile, Tile);
            _tile = SettingsUI.Panel(tile, DashTheme.Field, color.Transparent, DashTheme.RadiusControl);
            _month = SettingsUI.Label(tile, "Month", owner.Fonts.Medium, BigWords.Least, DashTheme.TextDim, TextHorizontalAlignment.Center,
                new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -17f), new float2(0f, -3f));
            _day = SettingsUI.Label(tile, "Day", owner.Fonts.Strong, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Center,
                new float2(0f, 0f), new float2(1f, 1f), new float2(0f, 2f), new float2(0f, -15f));
            _title = Words(row, "Title", owner.Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
            _meta = Words(row, "Meta", owner.Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            Delete = owner.Press(row, "Delete", "trash", BigAction.Look.Danger, () => Act(GroupAction.DeleteEvent));
            Host = owner.Press(row, "Host", "worlds", BigAction.Look.Plain, () => Act(GroupAction.HostEventWorld));
            Live = owner.Press(row, "Live", "live", BigAction.Look.Main, () => Act(GroupAction.JoinEventWorld));
        }

        private void Act(GroupAction action)
        {
            if (Item is GroupEventItem entry)
                _owner.Screen.Dispatch(action, string.Empty, entry.EventId);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupEventItem entry)
                return;
            SettingsUI.SetFill(_tile, BigPaint.Soft(entry.Tint));
            ListingStyle.SetText(_month, entry.Month);
            ListingStyle.SetText(_day, entry.Day);

            float width = _owner.Width, right = Edge;
            bool small = width < NarrowUnder;
            const float top = (RowHeight - ButtonHeight) * 0.5f;
            right = Beside(Delete, entry.CanDelete, GroupsLocale.Delete.Resolve(), small, width, right, top);
            right = Beside(Host, entry.CanHost, GroupsLocale.HostEventWorld.Resolve(), small, width, right, top);
            right = Beside(Live, entry.IsLive, GroupsLocale.EventLive.Resolve(), false, width, right, top);

            float room = MathF.Max(60f, width - right - TextLeft - 4f);
            ListingStyle.SetText(_title, entry.Title);
            ListingStyle.SetText(_meta, entry.Meta);
            SettingsUI.Place(_title.Slot, TextLeft, 12f, room, 20f);
            SettingsUI.Place(_meta.Slot, TextLeft, 34f, room, 17f);
        }
    }
}

internal sealed class GroupPostTemplate : GroupCardTemplate
{
    private const float TextTop = 34f;
    private const float Foot = 12f;

    public GroupPostTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => 72f;

    private float TextWidth(GroupPostItem post) => Width - Edge * 2f - (post.CanDelete ? ButtonHeight + Gap : 0f);

    private float TextHeight(GroupPostItem post) => Fit.Block(Fonts.Body, post.Text, SettingsMetrics.LabelSize, TextWidth(post)) + 2f;

    public override float HeightFor(ListingItem item) => item is GroupPostItem post ? TextTop + TextHeight(post) + Foot : Height;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new PostRow(this, row);

    internal sealed class PostRow : ListingRow
    {
        private readonly GroupPostTemplate _owner;
        private readonly Text _meta;
        private readonly Text _text;

        public BigAction Delete { get; }

        public PostRow(GroupPostTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            _meta = Words(row, "Meta", owner.Fonts.Medium, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            _text = Words(row, "Text", owner.Fonts.Body, SettingsMetrics.LabelSize, DashTheme.Text);
            Wraps(_text);
            Delete = owner.Press(row, "Delete", "trash", BigAction.Look.Danger, () =>
            {
                if (Item is GroupPostItem post)
                    owner.Screen.Dispatch(GroupAction.DeleteAnnouncement, string.Empty, post.PostId);
            });
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupPostItem post)
                return;
            float width = _owner.Width;
            float right = Beside(Delete, post.CanDelete, GroupsLocale.Delete.Resolve(), true, width, Edge - 4f, 9f);
            ListingStyle.SetText(_meta, post.Meta);
            ListingStyle.SetText(_text, post.Text);
            SettingsUI.Place(_meta.Slot, Edge, 11f, width - Edge - right, 17f);
            SettingsUI.Place(_text.Slot, Edge, TextTop, _owner.TextWidth(post), _owner.TextHeight(post));
        }
    }
}

internal sealed class GroupProseTemplate : GroupCardTemplate
{
    private const float Pad = 13f;

    public GroupProseTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => SettingsMetrics.RowHeight;

    private float TextHeight(string text) => Fit.Block(Fonts.Body, text, SettingsMetrics.LabelSize, Width - Edge * 2f) + 2f;

    public override float HeightFor(ListingItem item) => TextHeight(item.Label) + Pad * 2f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var text = SettingsUI.Label(row, "Text", Fonts.Body, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(Edge, Pad), new float2(-Edge, -Pad));
        Wraps(text);
        text.HitTarget.Value = false;
        return new ProseRow { Text = text };
    }

    private sealed class ProseRow : ListingRow
    {
        public required Text Text;

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Text, item.Label);
            ListingStyle.SetTextColor(Text, item.Interactable ? DashTheme.Text : BigPaint.RowGlyph);
        }
    }
}
