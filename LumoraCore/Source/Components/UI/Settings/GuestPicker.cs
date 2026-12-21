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

// the body of Add People. friends filter as you type, from two letters the same name search the people page uses
// finds anyone else, a U- id finds that one account. picks stay picked while the search changes, the dialog can be
// built again over the same picker and nothing is lost - xlinka
internal sealed class GuestPicker
{
    private const float FieldHeight = 40f;
    private const float Gap = 10f;
    private const float ListHeight = 300f;
    private const float StatusHeight = 20f;
    private const float SearchPause = 0.35f;
    private const int FoundMost = 20;
    private const int SearchMax = 64;
    private const string KindPick = "invitepick";

    public static float BodyHeight => FieldHeight + Gap + ListHeight + Gap + StatusHeight;

    private static readonly LocaleText Placeholder = "Settings.Servers.Lists.Add.Search".AsLocale("Search friends, or type a name or id");
    private static readonly LocaleText FriendsWord = "Settings.Servers.Lists.Add.Friends".AsLocale("Friends");
    private static readonly LocaleText OthersWord = "Settings.Servers.Lists.Add.Others".AsLocale("Everyone Else");
    private static readonly LocaleText PickedWord = "Settings.Servers.Lists.Add.Picked".AsLocale("Picked");
    private static readonly LocaleText NotFriend = "Settings.Servers.Lists.NotFriend".AsLocale("Not on your friends list");

    internal sealed record Person(string UserId, string Name, string? NameColor, string? Hash, bool Moving, string? Mode, string Line);

    private readonly SettingsFonts _fonts;
    private readonly Dashboard _dash;
    private readonly HashSet<string> _taken;
    private readonly List<Person> _chosen = new();
    private readonly Dictionary<string, Person> _shown = new(StringComparer.Ordinal);
    private readonly ListingItemSource _items = new();
    private List<Person> _found = new();
    private string _query = string.Empty;
    private string _foundFor = string.Empty;
    private float _wait = -1f;
    private bool _searching;
    private bool _searchFailed;
    private int _ask;
    private int _matches;

    private World? _world;
    private ModalHost? _modal;
    private ModalRequest? _request;
    private ListingView? _view;
    private DashScrollbar? _bar;
    private Text? _empty;
    private Text? _status;

    public LocaleText Problem;

    public IReadOnlyList<Person> Chosen => _chosen;
    internal string Query => _query;
    internal bool Searching => _searching || _wait >= 0f;
    internal string StatusShown => _status?.Content.Value ?? string.Empty;
    internal string EmptyShown => _empty != null && _empty.Slot.ActiveSelf.Value ? _empty.Content.Value : string.Empty;

    // taken = already on the list and the owner, never offered - xlinka
    public GuestPicker(SettingsFonts fonts, Dashboard dash, IEnumerable<string> taken)
    {
        _fonts = fonts;
        _dash = dash;
        _taken = new HashSet<string>(taken, StringComparer.Ordinal);
    }

    // added to the list, no longer picked and never offered again - xlinka
    public void Took(string userId)
    {
        _chosen.RemoveAll(p => p.UserId == userId);
        _taken.Add(userId);
    }

    private bool Alive => _view is { IsDestroyed: false } && _request != null && ReferenceEquals(_modal?.Current, _request);

    public void Build(Slot body, ModalHost modal)
    {
        _world = body.World;
        _modal = modal;
        _request = modal.Current;

        var field = SettingsUI.Child(body, "Search", new float2(0f, 1f), float2.One, new float2(0f, -FieldHeight), float2.Zero);
        var search = DashTextField.Attach(field, _fonts.Body, DashTheme.FontBody, Placeholder.Resolve(), SearchMax, BigPaint.CardRim);
        search.Text.Value = _query;
        search.EditingChanged += (_, text) => Typed(text);
        // Enter searches now, it must never answer the dialog - xlinka
        search.EditingFinished += (input, _) =>
        {
            if (input.Submitting && _query.Length >= 2 && _foundFor != _query)
                _wait = 0f;
        };

        var area = SettingsUI.Fill(body, "List", 0f, StatusHeight + Gap, 0f, FieldHeight + Gap);
        var viewport = SettingsUI.Fill(area, "Viewport");
        var templates = new ListingTemplateMapper { DefaultHeight = InvitePickTemplate.RowHeight };
        templates.Map<ListingHeader>(new OnTop(new SettingsSectionTemplate(_fonts)));
        templates.MapKind(KindPick, new OnTop(new InvitePickTemplate(_dash, _fonts, Toggle)));
        _view = ListingView.Attach(viewport, Style(), templates, _items);
        if (_view.Scroll != null)
            _view.Scroll.RowsActOnRelease.Value = true;
        _bar = BigPane.SlimBar(area);
        _bar.Bind(_view.Scroll, SettingsUI.Rect(viewport), _view.ContentSlot == null ? null : SettingsUI.Rect(_view.ContentSlot));
        _empty = SettingsUI.Label(area, "Empty", _fonts.Body, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Center,
            float2.Zero, float2.One, new float2(24f, 0f), new float2(-24f, 0f));
        _empty.WordWrap.Value = true;
        _empty.Ellipsis.Value = false;
        _empty.HitTarget.Value = false;
        _status = SettingsUI.Label(body, "Status", _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, StatusHeight));
        Draw();
    }

    private static ListingStyle Style() => new()
    {
        RowHeight = InvitePickTemplate.RowHeight,
        RowSpacing = 8f,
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

    // the settings tick, every tenth of a second or so - xlinka
    public void Step(float delta)
    {
        if (!Alive)
            return;
        _bar?.Refresh();
        if (_modal!.OptionButtons.Count > 1)
            ListingStyle.SetInteractable(_modal.OptionButtons[1], _chosen.Count > 0);
        if (_wait < 0f)
            return;
        _wait -= delta;
        if (_wait > 0f)
            return;
        _wait = -1f;
        Search(_query);
    }

    private void Typed(string? text)
    {
        text = (text ?? string.Empty).Trim();
        if (text == _query)
            return;
        _query = text;
        _wait = text.Length >= 2 ? SearchPause : -1f;
        if (text.Length < 2)
        {
            _ask++;
            _found = new();
            _foundFor = string.Empty;
            _searching = false;
            _searchFailed = false;
        }
        Problem = LocaleText.Empty;
        Draw();
        _view?.ResetToTop();
    }

    private static bool LooksLikeId(string text) => text.Length > 4 && text.StartsWith("U-", StringComparison.OrdinalIgnoreCase);

    private void Search(string words)
    {
        var client = Engine.Current?.CDNClient;
        var world = _world;
        if (client == null || world == null)
            return;
        int ask = ++_ask;
        _searching = true;
        Draw();
        _ = Task.Run(async () =>
        {
            var found = new List<Person>();
            bool failed = false;
            try
            {
                if (LooksLikeId(words))
                {
                    var card = await client.GetPublicUser("U-" + words[2..]).ConfigureAwait(false);
                    if (card is { Success: true, Data: { Id.Length: > 0 } one })
                        found.Add(new Person(one.Id, one.Username, one.NameColor, one.AvatarHash, one.AnimatedPictures, null, NotFriend.Resolve()));
                    failed = card is { Success: false } && card.Status != System.Net.HttpStatusCode.NotFound;
                }
                else
                {
                    var named = await client.SearchUsers(words, 0, FoundMost).ConfigureAwait(false);
                    foreach (var hit in named.Data ?? new List<UserSearchResult>())
                        found.Add(new Person(hit.Id, hit.Username, hit.NameColor, hit.AvatarHash, hit.AnimatedPictures, null, NotFriend.Resolve()));
                    failed = !named.Success;
                }
            }
            catch (Exception ex)
            {
                failed = true;
                Logging.Logger.Warn($"Settings: the people search did not go through: {ex.Message}");
            }
            world.RunSynchronously(() =>
            {
                if (ask != _ask)
                    return;
                _found = found;
                _foundFor = words;
                _searching = false;
                _searchFailed = failed;
                if (Alive)
                    Draw();
            });
        });
    }

    internal void Toggle(InvitePickItem item)
    {
        int at = _chosen.FindIndex(p => p.UserId == item.UserId);
        if (at >= 0)
            _chosen.RemoveAt(at);
        else if (_shown.TryGetValue(item.UserId, out var person))
            _chosen.Add(person);
        Problem = LocaleText.Empty;
        item.Picked = at < 0;
        _view?.RefreshValues();
        PaintStatus();
    }

    private void Draw()
    {
        if (_view == null || _view.IsDestroyed)
            return;
        _items.ClearAll();
        _shown.Clear();
        var social = Engine.Current?.Social;
        var friends = new List<Person>();
        if (social != null)
        {
            foreach (var friend in social.Friends)
            {
                if (string.IsNullOrEmpty(friend.UserId) || _taken.Contains(friend.UserId) || social.IsBlocked(friend.UserId))
                    continue;
                if (_query.Length > 0 && !friend.Username.Contains(_query, StringComparison.CurrentCultureIgnoreCase)
                    && !string.Equals(friend.UserId, _query, StringComparison.OrdinalIgnoreCase))
                    continue;
                friends.Add(new Person(friend.UserId, friend.Username, friend.NameColor, friend.AvatarHash, friend.AnimatedPictures,
                    friend.Presence?.Mode ?? StatusModes.Offline, PeopleFormat.WhereLine(friend.Presence)));
            }
        }
        friends.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

        var others = new List<Person>();
        if (_query.Length >= 2 && _foundFor == _query)
        {
            foreach (var person in _found)
            {
                if (string.IsNullOrEmpty(person.UserId) || _taken.Contains(person.UserId) || social?.FindFriend(person.UserId) != null
                    || social?.IsBlocked(person.UserId) == true)
                    continue;
                others.Add(person);
            }
        }

        // a pick the search no longer shows stays on top, a picked person never just vanishes - xlinka
        var held = new List<Person>();
        foreach (var person in _chosen)
        {
            if (!friends.Exists(p => p.UserId == person.UserId) && !others.Exists(p => p.UserId == person.UserId))
                held.Add(person);
        }
        _matches = friends.Count + others.Count;
        Section("picked", PickedWord, held);
        Section("friends", FriendsWord, friends);
        Section("others", OthersWord, others);

        bool empty = _shown.Count == 0;
        ListingStyle.SetActive(_empty!.Slot, empty);
        if (empty)
            ListingStyle.SetText(_empty, EmptyWords().Resolve());
        _view.RefreshValues();
        PaintStatus();
    }

    private LocaleText EmptyWords()
    {
        if (_query.Length == 0)
            return "Settings.Servers.Lists.Add.NoFriends".AsLocale("No friends left to add. Type a name or id to find anyone else.");
        if (_query.Length < 2)
            return "Settings.Servers.Lists.Add.KeepTyping".AsLocale("No friend called that. Keep typing to look further.");
        if (Searching)
            return "Settings.Servers.Lists.Add.Looking".AsLocale("Looking for {0}…", _query);
        if (_searchFailed)
            return "Settings.Servers.Unreachable".AsLocale("The account service could not be reached. Try again in a moment.");
        return LooksLikeId(_query)
            ? "Settings.Servers.Lists.Add.NoId".AsLocale("No account has the id {0}.", _query)
            : "Settings.Servers.Lists.Add.NoOne".AsLocale("No one called {0}.", _query);
    }

    private void Section(string key, in LocaleText title, List<Person> people)
    {
        if (people.Count == 0)
            return;
        _items.AddRoot(new ListingHeader("h." + key, title.Resolve() + "  " + people.Count));
        foreach (var person in people)
        {
            _shown[person.UserId] = person;
            _items.AddRoot(new InvitePickItem(key + "." + person.UserId)
            {
                UserId = person.UserId,
                Name = person.Name,
                NameTint = PeopleFormat.NameColor(person.NameColor),
                AvatarHash = person.Hash,
                Moving = person.Moving,
                Mode = person.Mode,
                Line = person.Line,
                Picked = _chosen.Exists(p => p.UserId == person.UserId),
            });
        }
    }

    private void PaintStatus()
    {
        if (_status == null || _status.IsDestroyed)
            return;
        LocaleText words;
        color ink = DashTheme.TextDim;
        if (!Problem.IsEmpty)
        {
            words = Problem;
            ink = DashTheme.Negative;
        }
        else if (Searching && _shown.Count > 0)
            words = "Settings.Servers.Lists.Add.Looking".AsLocale("Looking for {0}…", _query);
        else if (_query.Length > 0 && _matches == 0 && _shown.Count > 0)
            words = EmptyWords();
        else if (_chosen.Count == 0)
            words = "Settings.Servers.Lists.Add.PickSome".AsLocale("Pick the people to add.");
        else
            words = _chosen.Count == 1
                ? "Settings.Servers.Lists.Add.PickedOne".AsLocale("{0} picked.", _chosen[0].Name)
                : "Settings.Servers.Lists.Add.PickedMany".AsLocale("{0} people picked.", _chosen.Count);
        ListingStyle.SetText(_status, words.Resolve());
        ListingStyle.SetTextColor(_status, ink);
    }

    // rows the list makes after the dialog opened need the dialog's draw band, else they draw under it - xlinka
    private sealed class OnTop : ListingRowTemplate
    {
        private readonly ListingRowTemplate _inner;

        public OnTop(ListingRowTemplate inner) => _inner = inner;

        public override float Height => _inner.Height;
        public override float HeightFor(ListingItem item) => _inner.HeightFor(item);
        public override bool UsesRowBackground => _inner.UsesRowBackground;
        public override bool Joined => _inner.Joined;
        public override float GapAbove => _inner.GapAbove;
        public override bool RuleBelow(ListingItem item) => _inner.RuleBelow(item);
        public override float GapTo(ListingRowTemplate next, float spacing) => _inner.GapTo(next is OnTop top ? top._inner : next, spacing);
        public override void ConfigureRow(Slot row, ListingStyle style) => _inner.ConfigureRow(row, style);

        public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
        {
            if (row.GetComponent<DrawBatchRoot>() is { } chunk)
                chunk.OverlayLevel = 3;
            return _inner.Build(view, builder, row);
        }
    }
}
