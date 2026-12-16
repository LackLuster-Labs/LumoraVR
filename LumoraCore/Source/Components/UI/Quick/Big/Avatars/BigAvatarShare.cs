// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// shares look and wear only, save rights are set in the inventory
internal sealed class BigAvatarShare
{
    private const float LinkHeight = 58f;
    private const float Gap = 10f;
    private const float CellGap = 8f;
    private const float FoldUnder = 560f;

    public readonly Slot Slot;
    private const float LinkLine = 16f;

    private readonly BigAvatarsPage _page;
    private readonly Slot _link;
    private readonly Text _linkHead;
    private readonly Text _linkLine;
    private readonly ToggleSwitch _linkSwitch;
    private readonly BigAction _copy;
    private readonly Button _linkButton;
    private readonly Slot _list;
    private readonly ListingView _rows;
    private readonly ListingItemSource _items = new();
    private readonly DashScrollbar _bar;
    private readonly Text _none;
    private AvatarShelf.Avatar _avatar;
    private InventoryShareListing? _shares;
    private string _typed = string.Empty;
    private string _cutKey = string.Empty;
    private float2 _room;
    private bool _busy;
    private int _ask;
    private int _columns = 2;

    public bool LinkOn { get; private set; }
    public Slot LinkSlot => _link;
    public BigAction CopyButton => _copy;
    public string NoneShown => _none.Slot.ActiveSelf.Value ? _none.Content.Value : string.Empty;
    public int RowsShown { get; private set; }
    public bool Asking => _busy;

    // Kind is a friend or a group
    internal sealed record Person(string Kind, string Id, string Name, FriendInfo? Friend, InventoryShareGrant? Grant);

    internal sealed class LineItem : ListingItem
    {
        public readonly List<Person> People = new();

        public LineItem(string key) : base(key)
        {
        }
    }

    public BigAvatarShare(BigAvatarsPage page, Dashboard dash, Slot host)
    {
        Slot = host;
        _page = page;
        var regular = dash.Font.Target;
        var semibold = dash.FontSemibold.Target ?? regular;

        _link = SettingsUI.Child(host, "Link", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -LinkHeight), float2.Zero);
        _link.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(_link, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var head = SettingsUI.Label(_link, "Head", semibold, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(18f, -31f), new float2(-290f, -9f), shrinkToFit: true);
        LocaleTextRegistry.Bind(head, BigAvatarLocale.ShareLink);
        head.HitTarget.Value = false;
        _linkHead = head;
        _linkLine = SettingsUI.Label(_link, "Line", regular, 12.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(18f, -50f), new float2(-290f, -31f));
        _linkLine.WordWrap.Value = true;
        LocaleTextRegistry.Bind(_linkLine, BigAvatarLocale.ShareLinkLine);
        _linkLine.HitTarget.Value = false;
        _linkSwitch = ToggleSwitch.Build(SettingsUI.Child(_link, "Switch", new float2(1f, 0f), new float2(1f, 1f),
            new float2(-(ToggleSwitch.Width + 14f), 0f), new float2(-14f, 0f)), regular);
        _linkButton = _link.AttachComponent<Button>();
        _linkButton.Clicked += (_, _) => ToggleLink();
        _linkButton.HoverEntered += _ => SettingsUI.SetFill(plate, BigPaint.CardHover);
        _linkButton.HoverExited += _ => SettingsUI.SetFill(plate, BigPaint.Card);
        _copy = new BigAction(dash, SettingsUI.Child(_link, "Copy", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ToggleSwitch.Width + 14f + 150f), -17f), new float2(-(ToggleSwitch.Width + 28f), 17f)),
            "copy", BigAvatarLocale.ShareCopy, ActionColour.Of(ActionColour.Join), BigAction.Look.Plain, CopyLink, centred: true);

        _list = SettingsUI.Fill(host, "Friends", top: LinkHeight + Gap);
        var viewport = SettingsUI.Fill(_list, "Rows");
        var style = new ListingStyle { Font = regular, RowSpacing = CellGap, RowPadding = 0f };
        _rows = ListingView.Attach(viewport, style, new ListingTemplateMapper().Map<LineItem>(new BigAvatarShareTemplate(this, dash)), _items);
        viewport.GetComponent<Mask>()!.ShowShape.Value = false;
        _rows.Scroll!.RowsActOnRelease.Value = true;
        _bar = BigPane.SlimBar(_list);
        _bar.Bind(_rows.Scroll, SettingsUI.Rect(viewport), _rows.ContentSlot!.GetComponent<RectTransform>());

        _none = SettingsUI.Label(_list, "None", regular, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(40f, -90f), new float2(-40f, -40f));
        _none.WordWrap.Value = true;
        _none.HitTarget.Value = false;
        _none.Slot.ActiveSelf.Value = false;
    }

    public void Show(AvatarShelf.Avatar avatar)
    {
        if (avatar.Id != _avatar.Id)
        {
            _shares = null;
            _ask++;
            _busy = false;
        }
        _avatar = avatar;
        Draw();
    }

    public void Open()
    {
        _cutKey = string.Empty;
        _rows.ResetToTop();
        Call(Inventory.SharesAsync(_avatar.Entry), null);
    }

    // the list lays out a few frames after it changed, only then does the bar know if its needed
    public void Step() => _bar.Refresh();

    public void Find(string typed)
    {
        if (typed == _typed)
            return;
        _typed = typed;
        _rows.ResetToTop();
        Draw();
    }

    public void Layout(float width, float height)
    {
        var room = new float2(width, height);
        if (room == _room)
            return;
        _room = room;
        _columns = width < FoldUnder ? 1 : 2;
        _cutKey = string.Empty;
        if (_avatar.Entry.Id != null)
            Draw();
    }

    private void LayLink()
    {
        float right = ToggleSwitch.Width + (LinkOn ? 14f + 150f + 14f : 28f);
        int lines = BigAction.LinesFor(_linkLine.Content.Value, 12.5f, _room.x - 18f - right);
        float link = LinkHeight + (lines - 1) * LinkLine;
        SettingsUI.SetOffsets(SettingsUI.Rect(_link), new float2(0f, -link), float2.Zero);
        SettingsUI.SetOffsets(SettingsUI.Rect(_linkHead.Slot), new float2(18f, -31f), new float2(-right, -9f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_linkLine.Slot), new float2(18f, -(31f + lines * LinkLine + 3f)), new float2(-right, -31f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_list), float2.Zero, new float2(0f, -(link + Gap)));
    }

    private void Draw()
    {
        LinkOn = _shares?.Grants.Exists(g => g.Kind == Inventory.SharePublic) ?? _avatar.Entry.IsPublic;
        LayLink();
        _linkSwitch.SetValue(LinkOn, !_busy);
        ListingStyle.SetInteractable(_linkButton, !_busy);
        ListingStyle.SetActive(_copy.Slot, LinkOn);

        var people = new List<Person>();
        var has = new Dictionary<string, InventoryShareGrant>(StringComparer.Ordinal);
        if (_shares != null)
        {
            foreach (var grant in _shares.Grants)
            {
                if (grant.Kind == Inventory.ShareUser)
                    has[grant.Id] = grant;
                else if (grant.Kind == Inventory.ShareGroup)
                    people.Add(new Person(grant.Kind, grant.Id, grant.Name, null, grant));
            }
        }
        var friends = Engine.Current?.Social?.Friends ?? (IReadOnlyList<FriendInfo>)Array.Empty<FriendInfo>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var friend in friends)
        {
            known.Add(friend.UserId);
            people.Add(new Person(Inventory.ShareUser, friend.UserId, friend.Username, friend, has.GetValueOrDefault(friend.UserId)));
        }
        // shares with people who arent friends any more still have to be listed
        foreach (var grant in has.Values)
        {
            if (!known.Contains(grant.Id))
                people.Add(new Person(grant.Kind, grant.Id, grant.Name, null, grant));
        }
        people.Sort((a, b) => a.Grant != null != (b.Grant != null) ? (a.Grant != null ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        int all = people.Count;
        string find = _typed.Trim();
        if (find.Length > 0)
            people.RemoveAll(p => !p.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase));
        RowsShown = people.Count;
        ListingStyle.SetActive(_none.Slot, people.Count == 0);
        if (people.Count == 0)
            LocaleTextRegistry.Bind(_none, all > 0 ? BigAvatarLocale.NoFriendMatch(find) : BigAvatarLocale.NoFriends);
        Cut(people);
    }

    private void Cut(List<Person> people)
    {
        var key = new System.Text.StringBuilder();
        key.Append(_columns);
        foreach (var person in people)
            key.Append('|').Append(person.Id).Append(person.Name).Append(person.Friend?.AvatarHash).Append(person.Grant?.Status).Append(person.Grant != null);
        string cut = key.ToString();
        if (cut == _cutKey)
        {
            _rows.RefreshValues();
            return;
        }
        _cutKey = cut;
        _rows.HoldPlace();
        _items.Clear(string.Empty);
        for (int i = 0; i < people.Count; i += _columns)
        {
            var line = new LineItem("line" + i / _columns);
            for (int at = i; at < System.Math.Min(people.Count, i + _columns); at++)
                line.People.Add(people[at]);
            _items.AddRoot(line);
        }
        _rows.Refresh();
        _page.World?.RunInUpdates(2, () => _bar.Refresh());
    }

    internal int Columns => _columns;

    internal static LocaleText WordsFor(Person person) => person.Grant switch
    {
        null => BigAvatarLocale.HasNot,
        { Kind: Inventory.ShareGroup } => BigAvatarLocale.GroupHas,
        { Status: "pending" } => BigAvatarLocale.Asked,
        { Status: "not-accepted" } => BigAvatarLocale.SaidNo,
        _ => BigAvatarLocale.Has,
    };

    internal void Press(Person person)
    {
        if (person.Grant != null)
            Call(Inventory.UnshareAsync(_avatar.Entry, person.Kind, person.Id), InventoryScreenLocale.TakenBack(person.Name, _avatar.Name));
        else
            Call(Inventory.ShareAsync(_avatar.Entry, person.Kind, person.Id, Inventory.AccessRead), InventoryScreenLocale.SharedWithName(_avatar.Name, person.Name));
    }

    private void ToggleLink()
        => Call(LinkOn ? Inventory.UnshareAsync(_avatar.Entry, Inventory.SharePublic, null)
            : Inventory.ShareAsync(_avatar.Entry, Inventory.SharePublic, null, Inventory.AccessRead), LinkOn ? InventoryScreenLocale.LinkIsOff : InventoryScreenLocale.SharedPublic(_avatar.Name));

    private void CopyLink()
    {
        string? link = Inventory.LinkText(_avatar.Entry);
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (link == null || clipboard == null)
        {
            _page.Notice.Say(InventoryScreenLocale.CopyFailed, BigAvatarNotice.Tone.Bad);
            return;
        }
        clipboard.SetText(link);
        _page.Notice.Say(BigAvatarLocale.ShareCopied, BigAvatarNotice.Tone.Good);
    }

    private void Call(Task<ApiResponse<InventoryShareListing>> call, LocaleText? done)
    {
        if (_page.World is not { } ui)
            return;
        _busy = true;
        int ask = ++_ask;
        Draw();
        _ = call.ContinueWith(t =>
        {
            var answer = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            ui.RunSynchronously(() =>
            {
                if (_page.IsDestroyed || ask != _ask)
                    return;
                _busy = false;
                if (answer is { Success: true, Data: { } shares })
                {
                    _shares = shares;
                    if (done is { } words)
                    {
                        _page.Notice.Say(words, BigAvatarNotice.Tone.Good);
                        AvatarShelf.Want(now: true);
                    }
                }
                else
                    _page.Notice.Say(answer == null ? InventoryScreenLocale.Failed : LocaleText.Plain(Inventory.ShareProblem(answer)), BigAvatarNotice.Tone.Bad);
                Draw();
            });
        });
    }
}
