// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class GroupFormTemplate : GroupCardTemplate
{
    private const int MaxCells = 4;
    private const float LabelTop = 10f;
    private const float LabelHeight = 18f;
    private const float FieldTop = LabelTop + LabelHeight + 3f;
    private const float FieldHeight = SettingsMetrics.ControlHeight;
    private const float LineHeight = FieldTop + FieldHeight;
    private const float CompactTop = 12f;
    private const float Foot = 12f;
    private const float TextPad = 8f;
    private const float LongLeast = 88f;
    private const float FoldUnder = 460f;

    public GroupFormTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => LineHeight + Foot;

    private bool Folded(GroupFormItem form) => !form.Multiline && form.Cells.Count > 1 && Width < FoldUnder;

    private int LinesOf(GroupFormItem form) => Folded(form) ? form.Cells.Count : form.Lines;

    private static bool HasFoot(GroupFormItem form) => form.Multiline && form.PillLabel.Length > 0;

    private float ButtonRoom(GroupFormItem form) => form.PillLabel.Length > 0 && !form.Multiline ? BigAction.WidthFor(form.PillLabel) + Gap : 0f;

    private float LongHeight(GroupFormItem form)
    {
        string text = form.Cells.Count > 0 ? form.Cells[0].Read?.Invoke() ?? string.Empty : string.Empty;
        // a line to spare, the next word may be the one that wraps
        return text.Length == 0 ? LongLeast : MathF.Max(LongLeast,
            Fit.Block(Fonts.Body, text, SettingsMetrics.LabelSize, Width - Edge * 2f - DashTextField.TextInset * 2f)
            + SettingsRowFit.LineOf(Fonts.Body, SettingsMetrics.LabelSize) + TextPad * 2f);
    }

    private float HeightOf(GroupFormItem form)
        => form.Multiline ? (form.Compact ? CompactTop : FieldTop) + LongHeight(form) + (HasFoot(form) ? Gap + ButtonHeight : 0f) + Foot
            : form.Compact ? CompactTop + FieldHeight + Foot
            : LinesOf(form) * LineHeight + Foot;

    public override float HeightFor(ListingItem item) => item is GroupFormItem form ? HeightOf(form) : Height;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new FormRow(this, row);

    internal sealed class FormRow : ListingRow
    {
        internal sealed class CellParts
        {
            public Text Label = null!;
            public Slot Host = null!;
            public TextInput Input = null!;
            public Text? Text;
        }

        private readonly GroupFormTemplate _owner;
        private float _height;

        public readonly List<CellParts> Cells = new();
        public BigAction Send { get; }

        public FormRow(GroupFormTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            for (int i = 0; i < MaxCells; i++)
            {
                int index = i;
                var label = Words(row, "Label" + i, owner.Fonts.Medium, SettingsMetrics.HintSize, BigPaint.RowWord);
                var host = Part(row, "Field" + i);
                var input = DashTextField.Attach(host, owner.Fonts.Body, SettingsMetrics.LabelSize, string.Empty, 64, BigPaint.CardRim);
                input.EditingChanged += (_, text) => Write(index, text);
                input.EditingFinished += (_, text) => Enter(index, text);
                input.FocusLost += (_, _) => EndEdit();
                label.Slot.ActiveSelf.Value = false;
                host.ActiveSelf.Value = false;
                Cells.Add(new CellParts { Label = label, Host = host, Input = input, Text = host.FindChild("Text")?.GetComponent<Text>() });
            }
            Send = owner.Press(row, "Send", "check", BigAction.Look.Main, () =>
            {
                if (Item is GroupFormItem form)
                    owner.Screen.Dispatch(form.Pill, string.Empty, string.Empty);
            });
        }

        private void Write(int index, string text)
        {
            if (Item is not GroupFormItem form)
                return;
            if (index < form.Cells.Count)
                form.Cells[index].Write?.Invoke(text ?? string.Empty);
            if (form.Multiline && MathF.Abs(_owner.HeightOf(form) - _height) > 0.5f)
                View.Refresh();
        }

        private void Enter(int index, string text)
        {
            Write(index, text);
            if (Item is GroupFormItem form)
                form.Submit?.Invoke();
        }

        private void EndEdit()
        {
            if (Item != null)
                Bind(Item);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupFormItem form)
                return;
            _height = _owner.HeightOf(form);
            float width = _owner.Width, inner = width - Edge * 2f;
            bool folded = _owner.Folded(form);
            float fieldTop = form.Compact ? CompactTop : FieldTop;
            float button = _owner.ButtonRoom(form);
            int count = System.Math.Min(form.Cells.Count, Cells.Count);
            int lines = _owner.LinesOf(form);
            for (int line = 0; line < lines; line++)
            {
                float total = 0f;
                int onLine = 0;
                for (int i = 0; i < count; i++)
                {
                    if ((folded ? i : form.Cells[i].Line) != line)
                        continue;
                    total += MathF.Max(0.01f, form.Cells[i].Weight);
                    onLine++;
                }
                if (onLine == 0)
                    continue;
                float room = inner - (line == lines - 1 ? button : 0f) - Gap * (onLine - 1);
                float x = Edge, top = line * LineHeight;
                for (int i = 0; i < count; i++)
                {
                    if ((folded ? i : form.Cells[i].Line) != line)
                        continue;
                    float wide = room * MathF.Max(0.01f, form.Cells[i].Weight) / total;
                    var cell = Cells[i];
                    Fill(cell, form.Cells[i], form.Multiline);
                    SettingsUI.Place(cell.Label.Slot, x + 2f, top + LabelTop, wide - 2f, LabelHeight);
                    SettingsUI.Place(cell.Host, x, top + fieldTop, wide, form.Multiline ? _owner.LongHeight(form) : FieldHeight);
                    x += wide + Gap;
                }
            }
            for (int i = count; i < Cells.Count; i++)
            {
                ListingStyle.SetActive(Cells[i].Label.Slot, false);
                ListingStyle.SetActive(Cells[i].Host, false);
            }

            Send.Set(form.PillLabel, form.Pill == GroupAction.Invite ? "friends" : form.Pill == GroupAction.CreateEvent ? "calendar" : "shout");
            float at = HasFoot(form) ? fieldTop + _owner.LongHeight(form) + Gap
                : (lines - 1) * LineHeight + fieldTop + (FieldHeight - ButtonHeight) * 0.5f;
            Beside(Send, form.PillLabel.Length > 0, form.PillLabel, false, width, Edge, at);
        }

        private static void Fill(CellParts parts, GroupFormItem.Cell cell, bool multiline)
        {
            ListingStyle.SetActive(parts.Label.Slot, cell.Label.Length > 0);
            ListingStyle.SetActive(parts.Host, true);
            ListingStyle.SetText(parts.Label, cell.Label);

            var input = parts.Input;
            if (input.Multiline.Value != multiline)
                input.Multiline.Value = multiline;
            if (parts.Text != null)
            {
                if (parts.Text.WordWrap.Value != multiline)
                    parts.Text.WordWrap.Value = multiline;
                var align = multiline ? TextVerticalAlignment.Top : TextVerticalAlignment.Middle;
                if (parts.Text.VerticalAlignment.Value != align)
                    parts.Text.VerticalAlignment.Value = align;
                SettingsUI.SetOffsets(SettingsUI.Rect(parts.Text.Slot), new float2(DashTextField.TextInset, multiline ? TextPad : 0f),
                    new float2(-DashTextField.TextInset, multiline ? -TextPad : 0f));
            }
            if (!string.Equals(input.Placeholder.Value, cell.Placeholder, StringComparison.Ordinal))
                input.Placeholder.Value = cell.Placeholder;
            if (input.MaxLength.Value != cell.MaxLength)
                input.MaxLength.Value = cell.MaxLength;
            if (input.IsFocused)
                return;
            string value = cell.Read?.Invoke() ?? string.Empty;
            if (!string.Equals(input.Text.Value, value, StringComparison.Ordinal))
                input.Text.Value = value;
        }

        public override void Unbind()
        {
            foreach (var cell in Cells)
            {
                if (cell.Input.IsFocused)
                    cell.Input.Unfocus();
            }
        }
    }
}

// THE ICON OR THE BANNER
internal sealed class GroupPictureTemplate : GroupCardTemplate
{
    private const float Preview = 56f;
    private const float BannerWidth = 150f;
    private const float RowHeight = Preview + 24f;
    private const float FoldUnder = 560f;

    private readonly PeoplePictureCache _pictures;

    public GroupPictureTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit, PeoplePictureCache pictures) : base(screen, fonts, fit) => _pictures = pictures;

    public override float Height => RowHeight;
    public override float HeightFor(ListingItem item) => RowHeight + (Width < FoldUnder ? ButtonHeight + Gap : 0f);

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new PictureRow(this, row);

    internal sealed class PictureRow : ListingRow
    {
        private readonly GroupPictureTemplate _owner;
        private readonly Text _label;
        private readonly Text _status;
        private readonly Slot _markHost;
        private readonly GroupMark _mark;
        private readonly Slot _bannerHost;
        private readonly PeopleBanner _banner;

        public BigAction Choose { get; }
        public BigAction Remove { get; }

        public PictureRow(GroupPictureTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            _markHost = Part(row, "Icon");
            SettingsUI.Place(_markHost, Edge, 12f, Preview, Preview);
            _mark = GroupMark.Build(_markHost, owner.Fonts.Strong, DashTheme.RadiusControl, DashTheme.FontHeading);
            _bannerHost = Part(row, "Banner");
            SettingsUI.Place(_bannerHost, Edge, 12f, BannerWidth, Preview);
            _banner = PeopleBanner.Build(_bannerHost, DashTheme.RadiusControl);
            _label = Words(row, "Label", owner.Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
            _status = Words(row, "Status", owner.Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            Choose = owner.Press(row, "Choose", "image", BigAction.Look.Main, () =>
            {
                if (Item is GroupPictureItem picture)
                    owner.Screen.OpenPicker(picture.Banner ? GroupsScreen.GroupPick.Banner : GroupsScreen.GroupPick.Icon);
            });
            Remove = owner.Press(row, "Remove", "trash", BigAction.Look.Danger, () =>
            {
                if (Item is GroupPictureItem picture)
                    owner.Screen.ClearPicture(picture.Banner);
            });
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupPictureItem picture)
                return;
            ListingStyle.SetActive(_markHost, !picture.Banner);
            ListingStyle.SetActive(_bannerHost, picture.Banner);
            if (picture.Banner)
                _banner.Bind(_owner._pictures, picture.Hash, picture.Tint);
            else
                _mark.Bind(_owner._pictures, picture.Hash, picture.GroupTag, picture.Name, picture.Tint);

            float width = _owner.Width, right = Edge;
            bool under = width < FoldUnder;
            float top = under ? RowHeight - 4f : (RowHeight - ButtonHeight) * 0.5f;
            right = Beside(Remove, !string.IsNullOrEmpty(picture.Hash), PeopleLocale.Remove.Resolve(), false, width, right, top);
            right = Beside(Choose, true, PeopleLocale.ChooseFromInventory.Resolve(), false, width, right, top);
            float left = Edge + (picture.Banner ? BannerWidth : Preview) + 14f;
            float room = MathF.Max(60f, width - left - (under ? Edge : right + 4f));
            bool said = picture.Status.Length > 0;
            ListingStyle.SetText(_label, item.Label);
            ListingStyle.SetText(_status, picture.Status);
            ListingStyle.SetActive(_status.Slot, said);
            SettingsUI.Place(_label.Slot, left, said ? 20f : (RowHeight - 20f) * 0.5f, room, 20f);
            SettingsUI.Place(_status.Slot, left, 42f, room, 17f);
        }
    }
}

// buttons at the foot of a card, the first one sits outermost
internal sealed class GroupActionsTemplate : GroupCardTemplate
{
    private const int MaxButtons = 4;

    public GroupActionsTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => 52f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new ActionsRow(this, row);

    private static string IconOf(GroupAction action) => action switch
    {
        GroupAction.Save => "save",
        GroupAction.Create => "plus",
        GroupAction.EvenShare => "undo",
        _ => "close",
    };

    internal sealed class ActionsRow : ListingRow
    {
        private readonly GroupActionsTemplate _owner;
        public readonly List<BigAction> Buttons = new();

        public ActionsRow(GroupActionsTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            for (int i = 0; i < MaxButtons; i++)
            {
                int index = i;
                var button = owner.Press(row, "Action" + i, "check", BigAction.Look.Plain, () =>
                {
                    if (Item is GroupActionsItem actions && index < actions.Buttons.Count)
                        owner.Screen.Dispatch(actions.Buttons[index].Action, string.Empty, string.Empty);
                });
                button.Slot.ActiveSelf.Value = false;
                Buttons.Add(button);
            }
        }

        public override void Bind(ListingItem item)
        {
            if (item is not GroupActionsItem actions)
                return;
            float right = Edge;
            for (int i = 0; i < Buttons.Count; i++)
            {
                bool used = i < actions.Buttons.Count;
                var entry = used ? actions.Buttons[i] : default;
                if (used)
                    Buttons[i].Set(entry.Label, IconOf(entry.Action), entry.Danger ? BigAction.Look.Danger : entry.Lit ? BigAction.Look.Main : BigAction.Look.Plain);
                right = Beside(Buttons[i], used, entry.Label ?? string.Empty, false, _owner.Width, right, 10f);
            }
        }
    }
}

// THE POOL -xlinka
internal sealed class GroupStorageTemplate : GroupCardTemplate
{
    public GroupStorageTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => 40f;

    private float WordsHeight(ListingItem item) => Fit.Block(Fonts.Medium, item.Label, SettingsMetrics.LabelSize, Width - Edge * 2f);

    public override float HeightFor(ListingItem item) => WordsHeight(item) + 44f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var caption = Words(row, "Caption", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
        Wraps(caption);
        var track = SettingsUI.Child(row, "Track", float2.Zero, new float2(1f, 0f), new float2(Edge, 15f), new float2(-Edge, 23f));
        SettingsUI.Panel(track, DashTheme.Field, color.Transparent, 4f);
        var allocated = SettingsUI.Child(track, "Allocated", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(allocated, BigPaint.On(GroupsScreen.Hue, true), color.Transparent, 4f);
        var used = SettingsUI.Child(track, "Used", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(used, GroupsScreen.Hue, color.Transparent, 4f);
        return new StorageRow { Owner = this, Caption = caption, Allocated = SettingsUI.Rect(allocated), Used = SettingsUI.Rect(used) };
    }

    private sealed class StorageRow : ListingRow
    {
        public required GroupStorageTemplate Owner;
        public required Text Caption;
        public required RectTransform Allocated;
        public required RectTransform Used;

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Caption, item.Label);
            SettingsUI.Place(Caption.Slot, Edge, 11f, Owner.Width - Edge * 2f, Owner.WordsHeight(item) + 2f);
            if (item is not GroupStorageItem storage)
                return;
            float quota = storage.Quota > 0 ? storage.Quota : 0f;
            Show(Used, quota > 0f ? storage.Used / quota : 0f);
            Show(Allocated, quota > 0f ? storage.Allocated / quota : 0f);
        }

        private static void Show(RectTransform part, float fraction)
        {
            fraction = System.Math.Clamp(fraction, 0f, 1f);
            SettingsUI.SetAnchors(part, float2.Zero, new float2(fraction, 1f));
            ListingStyle.SetActive(part.Slot, fraction > 0f);
        }
    }
}

// THE OWNER'S SHARE -xlinka
internal sealed class GroupShareTemplate : GroupCardTemplate
{
    private const float ValueWidth = 96f;

    public GroupShareTemplate(GroupsScreen screen, SettingsFonts fonts, SettingsRowFit fit) : base(screen, fonts, fit) { }

    public override float Height => 92f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var top = new float2(0f, 1f);
        var caption = SettingsUI.Label(row, "Caption", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text,
            TextHorizontalAlignment.Left, top, float2.One, new float2(Edge, -32f), new float2(-(Edge + ValueWidth + 8f), -10f)).Shrinks();
        var value = SettingsUI.Label(row, "ShareValue", Fonts.Medium, SettingsMetrics.LabelSize, GroupsScreen.Hue,
            TextHorizontalAlignment.Right, float2.One, float2.One, new float2(-(Edge + ValueWidth), -32f), new float2(-Edge, -10f));

        var sliderHost = SettingsUI.Child(row, "Share", top, float2.One, new float2(Edge, -62f), new float2(-Edge, -38f));
        builder.PushStyle();
        builder.ForegroundColor(GroupsScreen.Hue);
        builder.DescendInto(sliderHost);
        var slider = builder.Slider(0f, 0f, 1f, null, DashTheme.Field);
        builder.Ascend();
        builder.PopStyle();
        var sliderRect = SettingsUI.Rect(slider.Slot);
        SettingsUI.SetAnchors(sliderRect, float2.Zero, float2.One);
        SettingsUI.SetOffsets(sliderRect, float2.Zero, float2.Zero);

        var handed = SettingsUI.Label(row, "Handed", Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph,
            TextHorizontalAlignment.Left, float2.Zero, new float2(1f, 0f), new float2(Edge, 9f), new float2(-Edge, 26f)).Shrinks();

        var listingRow = new ShareRow { Caption = caption, Value = value, Bar = slider, Handed = handed };
        var screen = Screen;
        slider.ValueChanged += (_, raw) =>
        {
            if (listingRow.Item is GroupShareItem)
                screen.PreviewShare(raw);
        };
        slider.Released += _ =>
        {
            if (listingRow.Item is GroupShareItem)
                screen.CommitShare(slider.Value.Value);
        };
        return listingRow;
    }

    private sealed class ShareRow : ListingRow
    {
        public required Text Caption;
        public required Text Value;
        public required Slider Bar;
        public required Text Handed;

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Caption, item.Label);
            if (item is not GroupShareItem share)
                return;
            long max = System.Math.Max(share.Min, share.Max);
            long pending = System.Math.Clamp(share.Pending?.Invoke() ?? share.Min, share.Min, max);
            ListingStyle.SetSlider(Bar, share.Min, System.Math.Max(share.Min + 1f, max), pending);
            ListingStyle.SetText(Value, GroupsFormat.Bytes(pending));
            ListingStyle.SetText(Handed, GroupsLocale.HandedOut(GroupsFormat.Bytes(share.Sliced)).Resolve());
        }
    }
}
