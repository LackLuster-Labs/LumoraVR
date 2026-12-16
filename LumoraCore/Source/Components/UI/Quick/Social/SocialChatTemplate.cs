// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialChatTemplate : ListingRowTemplate
{
    private const float Tall = 58f;
    private const float Face = 40f;
    private const float Badge = 18f;

    private readonly Dashboard _dash;
    private readonly Action<SocialEntry, SocialAct> _press;

    public SocialChatTemplate(Dashboard dash, Action<SocialEntry, SocialAct> press)
    {
        _dash = dash;
        _press = press;
    }

    public override float Height => Tall;
    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new ChatRow(_dash, row, _press);

    internal sealed class ChatRow : ListingRow
    {
        private readonly RoundedPanel _plate;
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly Text _line;
        private readonly Text _when;
        private readonly RectTransform _words;
        private readonly Slot _badge;
        private readonly Text _count;
        private bool _hovered;
        private bool _open;

        public SocialEntry? Person { get; private set; }
        public string LineShown => _line.Content.Value;

        public ChatRow(Dashboard dash, Slot row, Action<SocialEntry, SocialAct> press)
        {
            var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
            _plate = SettingsUI.Panel(row, color.Transparent, color.Transparent, 10f);
            var button = row.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = 10f;
            button.Clicked += (_, _) => { if (Person != null) press(Person, SocialAct.Chat); };
            button.HoverEntered += _ => { _hovered = true; Paint(); };
            button.HoverExited += _ => { _hovered = false; Paint(); };
            _face = new QuickFace(dash, SettingsUI.Child(row, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(8f, -Face * 0.5f), new float2(8f + Face, Face * 0.5f)), Face);
            var lines = QuickCentre.Column(row, "Lines", 4f, 8f + Face + 10f, 10f);
            _words = SettingsUI.Rect(lines);
            _name = QuickCentre.Word(lines, "Name", semibold, 14f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
            _line = QuickCentre.Word(lines, "Line", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left).Shrinks();
            _when = SettingsUI.Label(row, "When", dash.Font.Target, 11.5f, DashTheme.TextMuted, TextHorizontalAlignment.Right,
                new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-90f, 1f), new float2(-10f, 19f));
            _when.HitTarget.Value = false;
            _badge = SettingsUI.Child(row, "Badge", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-10f - Badge, -20f), new float2(-10f, -20f + Badge));
            SettingsUI.Panel(_badge, DashTheme.Negative, color.Transparent, Badge * 0.5f);
            _count = SettingsUI.FillLabel(_badge, "Count", semibold, 11.5f, DashTheme.OnAccent);
            _count.HitTarget.Value = false;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SocialChatItem chat)
                return;
            var person = chat.Person;
            Person = person;
            _open = chat.Open;
            _face.Bind(person.AccountId ?? person.Name, person.Name, person.Hash, person.Moving, person.Mode);
            ListingStyle.SetText(_name, person.Name);
            ListingStyle.SetTextColor(_name, person.NameInk);
            ListingStyle.SetText(_line, person.Line);
            ListingStyle.SetTextColor(_line, person.Unread > 0 ? DashTheme.Text : chat.Open ? DashTheme.TextDim : DashTheme.TextMuted);
            ListingStyle.SetText(_when, chat.When);
            // the day can be three words long, the name gives way
            float beside = MathF.Min(80f, MathF.Max(26f, FavouriteNotice.Ems(chat.When) * 11.5f)) + 18f;
            SettingsUI.SetOffsets(_words, new float2(8f + Face + 10f, 0f), new float2(-beside, 0f));
            ListingStyle.SetActive(_badge, person.Unread > 0);
            if (person.Unread > 0)
            {
                string count = person.Unread > 99 ? "99+" : person.Unread.ToString();
                ListingStyle.SetText(_count, count);
                float width = MathF.Max(Badge, 7f * count.Length + 10f);
                SettingsUI.SetOffsets(SettingsUI.Rect(_badge), new float2(-10f - width, -20f), new float2(-10f, -20f + Badge));
            }
            Paint();
        }

        private void Paint()
        {
            if (_plate.IsDestroyed)
                return;
            var hue = ActionColour.Of(ActionColour.Messages);
            SettingsUI.SetPaint(_plate, _open ? BigPaint.On(hue, _hovered) : _hovered ? DashTheme.Surface : color.Transparent,
                _open ? BigPaint.OnRim(hue) : color.Transparent);
        }

        public override void Unbind()
        {
            Person = null;
            _hovered = false;
        }
    }
}
