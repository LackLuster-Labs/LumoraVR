// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal sealed class SessionInvitePicker
{
    private const float TitleHeight = 24f;
    private const float HintHeight = 16f;
    private const float FooterHeight = 48f;
    private const float ButtonHeight = 32f;
    private const string KindPick = "invitepick";

    private readonly SettingsFonts _fonts;
    private readonly ListingItemSource _items = new();
    private readonly HashSet<string> _picked = new(StringComparer.Ordinal);
    private Slot? _root;
    private Text? _title;
    private Text? _hint;
    private Slot? _listArea;
    private ListingView? _list;
    private DashScrollbar? _bar2;
    private Text? _status;
    private BigAction? _send;
    private Slot? _footer;
    private BigEmpty? _nobody;
    private World? _world;
    private bool _sending;
    private string _signature = string.Empty;

    public SessionInvitePicker(SettingsFonts fonts) => _fonts = fonts;

    public bool IsShown => _root != null && !_root.IsDestroyed && _root.ActiveSelf.Value;
    public Slot? Root => _root;
    internal ListingView? List => _list;
    internal IReadOnlyCollection<string> Picked => _picked;
    internal string StatusText => _status?.Content.Value ?? string.Empty;
    internal bool Sending => _sending;

    public event Action? Closed;

    public void Build(Dashboard dash, Slot host, Action markDirty)
    {
        _root = SettingsUI.Fill(host, "Invite");
        var back = SettingsUI.Child(_root, "Close", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -(4f + ButtonHeight)), new float2(ButtonHeight, -4f));
        BigTitleRow.IconButton(dash, back, "back", 14f, InviteLocale.Close, () => Hide(), plated: true);
        _title = SettingsUI.Label(_root, "Title", _fonts.Strong, 20f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(ButtonHeight + 12f, -TitleHeight), float2.Zero).Shrinks();
        _hint = SettingsUI.Label(_root, "Hint", _fonts.Body, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(ButtonHeight + 12f, -(TitleHeight + HintHeight)), new float2(0f, -TitleHeight));
        _hint.WordWrap.Value = true;
        _hint.Ellipsis.Value = false;

        _listArea = SettingsUI.Fill(_root, "List", 0f, FooterHeight + 4f, 0f, TitleHeight + HintHeight + 12f);
        var viewport = SettingsUI.Fill(_listArea, "Viewport");
        var templates = new ListingTemplateMapper { DefaultHeight = InvitePickTemplate.RowHeight };
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.MapKind(KindPick, new InvitePickTemplate(dash, _fonts, Toggle));
        _list = ListingView.Attach(viewport, Style(), templates, _items);
        if (_list.Scroll != null)
            _list.Scroll.RowsActOnRelease.Value = true;
        _bar2 = BigPane.SlimBar(_listArea);
        _bar2.Bind(_list.Scroll, SettingsUI.Rect(viewport), _list.ContentSlot == null ? null : SettingsUI.Rect(_list.ContentSlot), markDirty);
        _nobody = new BigEmpty(dash, _root, SessionScreen.Hue);

        _footer = SettingsUI.Child(_root, "Footer", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FooterHeight));
        SettingsUI.Child(_footer, "Rule", new float2(0f, 1f), float2.One, new float2(0f, -1f), float2.Zero).AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        _status = SettingsUI.Label(_footer, "Status", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, float2.Zero);
        _status.WordWrap.Value = true;
        _status.Ellipsis.Value = true;
        _send = new BigAction(dash, SettingsUI.Child(_footer, "Send", new float2(1f, 0f), new float2(1f, 0f), float2.Zero, float2.Zero), "friends", InviteLocale.Send, SessionScreen.Hue, BigAction.Look.Main, Send);

        _root.ActiveSelf.Value = false;
    }

    private static ListingStyle Style() => new()
    {
        RowHeight = InvitePickTemplate.RowHeight,
        RowSpacing = 10f,
        RowFill = BigPaint.Card,
        RowBorder = BigPaint.CardRim,
        RowSelectedFill = DashTheme.SurfaceHover,
        ControlFill = DashTheme.Surface,
        NeutralFill = DashTheme.Surface,
        AccentFill = DashTheme.Accent,
        WarningFill = DashTheme.Negative,
        DisabledFill = DashTheme.Field,
        Accent = DashTheme.Accent,
        TextPrimary = DashTheme.Text,
        TextDim = DashTheme.TextDim,
        TextDisabled = DashTheme.TextMuted,
        HeaderText = DashTheme.TextMuted,
    };

    public void Show(World? world)
    {
        if (_root == null || _root.IsDestroyed)
            return;
        if (!ReferenceEquals(world, _world))
        {
            _picked.Clear();
            SetStatus(string.Empty, DashTheme.TextDim);
        }
        _world = world;
        _signature = string.Empty;
        _root.ActiveSelf.Value = true;
        Refresh();
        _list?.ResetToTop();
    }

    public void Hide(bool notify = true)
    {
        if (_root == null || _root.IsDestroyed || !_root.ActiveSelf.Value)
            return;
        _root.ActiveSelf.Value = false;
        if (notify)
            Closed?.Invoke();
    }

    public void Tick()
    {
        if (!IsShown)
            return;
        LayHint();
        _bar2?.Refresh();
        if (!string.Equals(Signature(), _signature, StringComparison.Ordinal))
            Refresh();
    }

    private string Signature()
    {
        var social = Engine.Current?.Social;
        var right = SessionInvites.RightOf(_world, _world?.LocalUser);
        var text = new System.Text.StringBuilder();
        text.Append(right.Way).Append(right.Bar).Append('|').Append(_world?.UserCount ?? 0).Append('|').Append(social?.IsReady ?? false);
        if (social != null)
        {
            foreach (var friend in social.Friends)
                text.Append(friend.UserId).Append(friend.Presence?.Mode).Append(friend.Presence?.WorldName).Append(',');
        }
        return text.ToString();
    }

    private void Refresh()
    {
        if (_list == null || _title == null || _hint == null || _nobody == null || _listArea == null || _send == null || _footer == null)
            return;
        _signature = Signature();
        var world = _world;
        string name = world == null ? string.Empty
            : string.IsNullOrEmpty(world.WorldName?.Value) ? world.Name : world.WorldName!.Value;
        ListingStyle.SetText(_title, InviteLocale.InviteTo(name).Resolve());
        var right = SessionInvites.RightOf(world, world?.LocalUser);
        var social = Engine.Current?.Social;

        _items.ClearAll();
        bool open = right.Allowed && social != null;
        if (open)
            AddFriends(social!, world!);
        bool empty = open && _items.ItemsAt(string.Empty).Count == 0;
        PeopleShow.Set(_listArea, open && !empty);
        PeopleShow.Set(_hint.Slot, open);
        PeopleShow.Set(_nobody.Slot, !open || empty);
        ListingStyle.SetText(_hint, InviteLocale.PickerHint.Resolve());
        _nobody.Say(!right.Allowed ? InviteLocale.Bar(right.Bar) : social == null ? InviteLocale.BarSignedOut : InviteLocale.PickerEmpty, open ? "friends" : "lock");
        PeopleShow.Set(_footer, open && !empty);
        PaintSend();
        LayHint();
        _list.RefreshValues();
    }

    private void LayHint()
    {
        float width = SettingsUI.Rect(_root!).ArrangedRect.width - ButtonHeight - 12f;
        if (width < 60f)
            return;
        float tall = BigAction.LinesFor(_hint!.Content.Value, 12.5f, width) * HintHeight;
        SettingsUI.SetOffsets(SettingsUI.Rect(_hint.Slot), new float2(ButtonHeight + 12f, -(TitleHeight + tall)), new float2(0f, -TitleHeight));
        SettingsUI.SetOffsets(SettingsUI.Rect(_listArea!), new float2(0f, FooterHeight + 4f), new float2(0f, -(TitleHeight + tall + 12f)));
    }

    private void AddFriends(ISocialService social, World world)
    {
        var here = new HashSet<string>(StringComparer.Ordinal);
        foreach (var user in world.GetAllUsers())
        {
            var id = user?.AccountId?.Value;
            if (!string.IsNullOrEmpty(id))
                here.Add(id);
        }
        var online = new List<FriendInfo>();
        var offline = new List<FriendInfo>();
        foreach (var friend in social.Friends)
            (PeopleFormat.IsOnline(friend.Presence?.Mode) ? online : offline).Add(friend);
        Comparison<FriendInfo> byName = (a, b) => string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase);
        online.Sort(byName);
        offline.Sort(byName);
        _picked.RemoveWhere(id => social.FindFriend(id) == null || here.Contains(id));
        Section("online", InviteLocale.PickerOnline, online, here);
        Section("offline", InviteLocale.PickerOffline, offline, here);
    }

    private void Section(string key, Lumora.Core.Localization.LocaleText title, List<FriendInfo> friends, HashSet<string> here)
    {
        if (friends.Count == 0)
            return;
        _items.AddRoot(new ListingHeader("h." + key, title.Resolve() + "  " + friends.Count));
        foreach (var friend in friends)
        {
            var presence = friend.Presence;
            _items.AddRoot(new InvitePickItem("f." + friend.UserId)
            {
                UserId = friend.UserId,
                Name = friend.Username,
                NameTint = PeopleFormat.NameColor(friend.NameColor),
                AvatarHash = friend.AvatarHash,
                Moving = friend.AnimatedPictures,
                Mode = presence?.Mode ?? StatusModes.Offline,
                Line = PeopleFormat.WhereLine(presence),
                Here = here.Contains(friend.UserId),
                Picked = _picked.Contains(friend.UserId),
            });
        }
    }

    internal void Toggle(InvitePickItem item)
    {
        if (_sending || item.Here)
            return;
        if (!_picked.Remove(item.UserId))
            _picked.Add(item.UserId);
        item.Picked = _picked.Contains(item.UserId);
        PaintSend();
        _list?.RefreshValues();
    }

    private void PaintSend()
    {
        if (_send == null || _status == null)
            return;
        int count = _picked.Count;
        _send.Set(_sending ? InviteLocale.Sending : count > 0 ? InviteLocale.SendCount(count) : InviteLocale.Send);
        _send.SetAvailable(!_sending && count > 0);
        float wide = BigAction.WidthFor(_send.Word);
        SettingsUI.SetOffsets(SettingsUI.Rect(_send.Slot), new float2(-wide, 0f), new float2(0f, ButtonHeight));
        SettingsUI.SetOffsets(SettingsUI.Rect(_status.Slot), float2.Zero, new float2(-(wide + 14f), -10f));
    }

    private void SetStatus(string text, in color tint)
    {
        if (_status == null)
            return;
        ListingStyle.SetText(_status, text);
        ListingStyle.SetTextColor(_status, tint);
    }

    private void Send()
    {
        var world = _world;
        var social = Engine.Current?.Social;
        if (_sending || world == null || social == null || _picked.Count == 0 || _root == null)
            return;
        var ids = new List<string>(_picked);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in ids)
            names[id] = social.FindFriend(id)?.Username ?? id;
        _sending = true;
        PaintSend();
        SetStatus(InviteLocale.Sending.Resolve(), DashTheme.TextDim);
        var own = _root.World;
        _ = InviteSender.SendAsync(world, ids).ContinueWith(t =>
        {
            var outcomes = t.IsCompletedSuccessfully ? t.Result : null;
            string? why = t.IsCompletedSuccessfully ? null : t.Exception?.GetBaseException().Message;
            own?.RunInUpdates(0, () => Done(outcomes, why, names));
        });
    }

    private void Done(IReadOnlyList<InviteOutcome>? outcomes, string? why, Dictionary<string, string> names)
    {
        _sending = false;
        if (_root == null || _root.IsDestroyed)
            return;
        var sent = new List<string>();
        var failed = new List<string>();
        foreach (var outcome in outcomes ?? Array.Empty<InviteOutcome>())
        {
            string name = names.TryGetValue(outcome.UserId, out var known) ? known : outcome.UserId;
            if (outcome.Sent)
            {
                sent.Add(name);
                _picked.Remove(outcome.UserId);
            }
            else
            {
                failed.Add(InviteLocale.Failed(name, PeopleScreen.Why(outcome)).Resolve());
            }
        }
        if (outcomes == null)
            failed.Add(why ?? PeopleLocale.ActionFailed.Resolve());
        string done = sent.Count == 1 ? InviteLocale.SentTo(sent[0]).Resolve()
            : sent.Count > 1 ? InviteLocale.SentMany(sent.Count).Resolve() : string.Empty;
        string text = string.Join("  ", failed.Count > 0 && done.Length > 0 ? new[] { done, string.Join("  ", failed) }
            : failed.Count > 0 ? failed.ToArray() : new[] { done });
        SetStatus(text, failed.Count > 0 ? DashTheme.Warning : DashTheme.Positive);
        _signature = string.Empty;
        Refresh();
    }
}

internal sealed class InvitePickItem : ListingItem
{
    public string UserId = string.Empty;
    public string Name = string.Empty;
    public color NameTint = DashTheme.Text;
    public string? AvatarHash;
    public bool Moving;
    public string? Mode;
    public string Line = string.Empty;
    public bool Here;
    public bool Picked;

    public InvitePickItem(string key) : base(key)
    {
        Kind = "invitepick";
    }
}

internal sealed class InvitePickTemplate : ListingRowTemplate
{
    public const float RowHeight = 54f;
    private const float Face = 36f;
    private const float FaceLeft = 12f;
    private const float TextLeft = FaceLeft + Face + 12f;
    private const float Box = 22f;
    private const float Edge = 16f;
    private const float HereWidth = 110f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;
    private readonly Action<InvitePickItem> _toggle;

    public InvitePickTemplate(Dashboard dash, SettingsFonts fonts, Action<InvitePickItem> toggle)
    {
        _dash = dash;
        _fonts = fonts;
        _toggle = toggle;
    }

    public override float Height => RowHeight;
    public override bool Joined => true;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new PickRow(this, row);

    private sealed class PickRow : ListingRow
    {
        private readonly CardRow _card;
        private readonly Button _press;
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly Text _line;
        private readonly Slot _box;
        private readonly RoundedPanel _boxPlate;
        private readonly Slot _tick;
        private readonly Text _here;
        private bool _hovered;

        public PickRow(InvitePickTemplate owner, Slot row)
        {
            _card = SettingsUI.Card(row);
            _press = row.AttachComponent<Button>();
            _press.Clicked += (_, _) =>
            {
                if (Item is InvitePickItem item)
                    owner._toggle(item);
            };
            _press.HoverEntered += _ => { _hovered = true; Paint(); };
            _press.HoverExited += _ => { _hovered = false; Paint(); };
            var face = SettingsUI.Child(row, "Face", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
            SettingsUI.Place(face, FaceLeft, (RowHeight - Face) * 0.5f, Face, Face);
            _face = new QuickFace(owner._dash, face, Face, behind: BigPaint.Card);
            _name = SettingsUI.Label(row, "Name", owner._fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
                new float2(0f, 1f), float2.One, new float2(TextLeft, -28f), new float2(-(HereWidth + Edge), -8f)).Shrinks();
            _name.HitTarget.Value = false;
            _line = SettingsUI.Label(row, "Line", owner._fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
                new float2(0f, 1f), float2.One, new float2(TextLeft, -46f), new float2(-(HereWidth + Edge), -29f)).Shrinks();
            _line.HitTarget.Value = false;
            var right = new float2(1f, 0.5f);
            _box = SettingsUI.Child(row, "Box", right, right, new float2(-(Edge + Box), -Box * 0.5f), new float2(-Edge, Box * 0.5f));
            _boxPlate = SettingsUI.Panel(_box, DashTheme.Field, BigPaint.CardRim, 6f);
            _tick = SettingsUI.Child(_box, "Tick", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-6f, -6f), new float2(6f, 6f));
            var tick = _tick.AttachComponent<Image>();
            tick.Texture.Target = owner._dash.IconProvider("check");
            tick.PreserveAspect.Value = true;
            tick.HitTarget.Value = false;
            tick.Tint.Value = DashTheme.OnAccent;
            _here = SettingsUI.Label(row, "Here", owner._fonts.Medium, SettingsMetrics.HintSize, DashTheme.Positive, TextHorizontalAlignment.Right,
                right, right, new float2(-(Edge + HereWidth), -10f), new float2(-Edge, 10f)).Shrinks();
            _here.HitTarget.Value = false;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not InvitePickItem pick)
                return;
            _face.Bind(pick.UserId, pick.Name, pick.AvatarHash, pick.Moving, pick.Mode);
            ListingStyle.SetText(_name, pick.Name);
            ListingStyle.SetTextColor(_name, pick.Here ? DashTheme.TextDim : pick.NameTint);
            ListingStyle.SetText(_line, pick.Line);
            PeopleShow.Set(_box, !pick.Here);
            PeopleShow.Set(_here.Slot, pick.Here);
            if (pick.Here)
                ListingStyle.SetText(_here, InviteLocale.PickerHere.Resolve());
            PeopleShow.Set(_tick, pick.Picked);
            SettingsUI.SetPaint(_boxPlate, pick.Picked ? DashTheme.Accent : DashTheme.Field, pick.Picked ? DashTheme.Accent : BigPaint.CardRim);
            ListingStyle.SetInteractable(_press, !pick.Here);
            Paint();
        }

        public override void Unbind()
        {
            _hovered = false;
            _face.Clear();
        }

        private void Paint()
            => SettingsUI.SetCard(_card, _hovered && Item is InvitePickItem { Here: false } ? DashTheme.Surface : BigPaint.Card, BigPaint.CardRim);
    }
}
