// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class BigSocialPage : QuickPage
{
    private const float PadTop = 16f;
    private const float Side = 20f;
    private const float Gap = 12f;
    internal const float Foot = 14f;
    private const float WordsMove = 20f;
    private const float LowUnder = 420f;
    private const float LowMargin = 8f;

    private static readonly (QuickMenu.SocialSection Section, string Icon, LocaleText Word)[] Rows =
    {
        (QuickMenu.SocialSection.Where, "location", SocialText.Where),
        (QuickMenu.SocialSection.Friends, "friends", SocialText.All),
        (QuickMenu.SocialSection.Messages, "chat", QuickLocale.Messages),
        (QuickMenu.SocialSection.Requests, "plus", QuickLocale.Requests),
        (QuickMenu.SocialSection.Here, "session", QuickLocale.PeopleHere),
        (QuickMenu.SocialSection.Blocked, "lock", SocialText.Blocked),
    };

    private SocialDesk _desk = null!;
    private BigSideList? _side;
    private BigTitleRow? _head;
    private Slot? _headSlot;
    private Slot? _listHost;
    private Slot? _chatHost;
    private Slot? _personHost;
    private Slot? _borrowHost;
    private SocialList? _list;
    private SocialChats? _chats;
    private SocialPersonPane? _person;
    private SocialJoinStrip? _strip;
    private readonly GroupFaces _faces = new();

    private QuickMenu.SocialSection _section = QuickMenu.SocialSection.Where;
    private string _personId = string.Empty;
    private readonly List<string> _before = new();
    private PeopleScreen.Part _borrowed = PeopleScreen.Part.Whole;
    private PeopleScreen? _people;

    private ISocialService? _bound;
    private bool _dirty = true;
    private static readonly string[] SideParts = { "Side", "SideRule" };
    // content offset to put back while the side rows are hidden, null = the rows are showing
    private float2? _sideAway;
    private bool _keepPlace;
    private bool _shown;
    private int _worlds = -1;
    private int _inbox = -1;
    private float _age;
    private float2 _laidFor;
    private World? _focused;
    private float _width;

    public override LocaleText Title => QuickLocale.TabSocial;

    internal BigSideList? SideList => _side;
    internal BigTitleRow? Head => _head;
    internal SocialList? List => _list;
    internal SocialChats? Chats => _chats;
    internal SocialPersonPane? PersonPane => _person;
    internal SocialJoinStrip? Strip => _strip;
    internal PeopleScreen.Part Borrowed => _borrowed;
    public QuickMenu.SocialSection Section => _section;
    public string PersonShown => _personId;
    public bool Searching => _query.Length > 0;

    protected override void Build(Slot root, Dashboard dash)
    {
        _desk = new SocialDesk(this, Redraw);
        _side = new BigSideList(dash, root, ActionColour.Of(ActionColour.Friends), id => PickSection((QuickMenu.SocialSection)id));
        foreach (var (section, icon, word) in Rows)
            _side.Add((int)section, icon, word);
        _side.AddButton("avatar", SocialText.Mine, ActionColour.Of(ActionColour.Profile), PressMine);

        _headSlot = SettingsUI.Child(_side.Content, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + 32f)), new float2(-Side, -PadTop));
        _head = new BigTitleRow(dash, _headSlot, () => Back(), SocialText.Find, Typed, SearchNow);
        _listHost = Area("List");
        _list = new SocialList(dash, _listHost, SocialCard.Wide, Press, PressPlace, foot: Rich ? DashWindow.GripSize - Foot : 0f);
        _chatHost = Area("Chats");
        _chatHost.ActiveSelf.Value = false;
        _chats = new SocialChats(this, dash, _chatHost);
        _personHost = Area("Person");
        _personHost.ActiveSelf.Value = false;
        _borrowHost = Area("Borrowed");
        _borrowHost.AttachComponent<Mask>().ShowShape.Value = false;
        _borrowHost.ActiveSelf.Value = false;
        _strip = new SocialJoinStrip(dash, SettingsUI.Child(_side.Content, "Joining", float2.Zero, new float2(1f, 0f),
            new float2(Side, Foot), new float2(-Side, Foot + SocialJoinStrip.Height)));
    }

    private Slot Area(string name) => SettingsUI.Fill(_side!.Content, name, Side, Foot, Side, PadTop + 32f + Gap);

    internal void ShowSection(QuickMenu.SocialSection section)
    {
        if (_side == null)
            return;
        _before.Clear();
        _personId = string.Empty;
        _borrowed = PeopleScreen.Part.Whole;
        _section = section;
        _desk.Refused.Clear();
        ClearSearch();
        Turn(top: true);
    }

    private void PickSection(QuickMenu.SocialSection section)
    {
        if (section == QuickMenu.SocialSection.Messages)
            _chats?.Close();
        ShowSection(section);
    }

    internal void ShowPerson(string accountId)
    {
        _before.Clear();
        _personId = string.Empty;
        // opened from outside a person belongs under Friends, not under whatever section was left open here
        if (_section is QuickMenu.SocialSection.Messages or QuickMenu.SocialSection.Blocked)
            _section = QuickMenu.SocialSection.Friends;
        ClearSearch();
        Enter(accountId);
    }

    internal void ShowChat(string accountId)
    {
        if (Engine.Current?.Social is { IsReady: true } social && !social.IsFriend(accountId))
        {
            ShowPerson(accountId);
            return;
        }
        _chats?.Open(accountId);
        ShowSection(QuickMenu.SocialSection.Messages);
    }

    internal void ShowReport(string accountId)
    {
        if (_personId != accountId)
            ShowPerson(accountId);
        Borrow(PeopleScreen.Part.Report);
    }

    internal override void Reselected() => ShowSection(QuickMenu.SocialSection.Where);

    private void PressMine()
    {
        if (Engine.Current?.Social?.SelfId is { } self)
            Enter(self);
        else
            SignIn();
    }

    private void Enter(string accountId)
    {
        if (_side == null || accountId.Length == 0 || accountId == _personId)
            return;
        if (_personId.Length > 0)
            _before.Add(_personId);
        _borrowed = PeopleScreen.Part.Whole;
        _personId = accountId;
        Turn(top: true);
    }

    protected internal override bool Back()
    {
        if (_borrowed != PeopleScreen.Part.Whole)
        {
            Borrow(PeopleScreen.Part.Whole);
            return true;
        }
        if (_personId.Length > 0)
        {
            _personId = string.Empty;
            if (_before.Count > 0)
            {
                _personId = _before[^1];
                _before.RemoveAt(_before.Count - 1);
            }
            Turn(top: false);
            return true;
        }
        if (Searching)
        {
            _head!.Clear();
            return true;
        }
        return _section == QuickMenu.SocialSection.Messages && _chats!.Back();
    }

    internal void Borrow(PeopleScreen.Part part)
    {
        if (_borrowed == part)
            return;
        _borrowed = part;
        Turn(top: false);
    }

    private void OnPartOver()
    {
        // the people screen is shared so the other menus page gets this event too
        if (!_shown)
            return;
        if (_borrowed != PeopleScreen.Part.Whole)
            Borrow(PeopleScreen.Part.Whole);
        else if (_chatHost!.ActiveSelf.Value)
            _chats!.Close();
    }

    internal void Turn(bool top)
    {
        bool borrowed = _borrowed != PeopleScreen.Part.Whole;
        bool person = !borrowed && _personId.Length > 0;
        bool chats = !borrowed && !person && ShowsChats;
        ListingStyle.SetActive(_borrowHost!, borrowed);
        ListingStyle.SetActive(_personHost!, person);
        ListingStyle.SetActive(_chatHost!, chats);
        ListingStyle.SetActive(_listHost!, !borrowed && !person && !chats);
        _side!.Select(_personId.Length > 0 && _personId == Engine.Current?.Social?.SelfId ? -1 : (int)_section);
        if (!borrowed && !chats)
            LetScreen();
        if (person)
        {
            _person ??= new SocialPersonPane(this, Dash!, _personHost!, _desk, Rich);
            _person.Show(_personId, top);
        }
        _keepPlace = !top;
        _dirty = true;
        Lay();
        if (borrowed)
            TakeScreen(_borrowHost!)?.ShowPart(_borrowed, _personId);
        else if (chats)
            _chats!.Show();
        Poll();
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private bool ShowsChats => _section == QuickMenu.SocialSection.Messages && !Searching && Engine.Current?.Social is { IsReady: true };

    internal PeopleScreen? TakeScreen(Slot area)
    {
        var people = Frame?.TakePeople(area);
        if (people == null)
            return null;
        if (!ReferenceEquals(people, _people))
        {
            if (_people != null)
                _people.PartOver -= OnPartOver;
            people.PartOver += OnPartOver;
            _people = people;
        }
        return people;
    }

    internal bool Writes(string accountId) => Frame?.Writes(accountId) == true;

    // hand the people screen back whole, its own window expects to find it that way
    internal void LetScreen()
    {
        if (_people is not { IsDestroyed: false } people || people.Shows == PeopleScreen.Part.Whole)
            return;
        Frame?.LetPeople(people);
    }

    protected override void OnShown()
    {
        _shown = true;
        WorldDirectory.Wake();
        if (Engine.Current?.Social is { IsReady: true } social && Dash != null)
            QuickFaces.Of(Dash).FetchAhead(social);
        if (_side != null)
            Turn(top: false);
    }

    protected override void OnHidden()
    {
        _shown = false;
        _strip?.Drop();
        LetScreen();
    }

    public override void OnDestroy()
    {
        Bind(null);
        if (_people != null)
            _people.PartOver -= OnPartOver;
        base.OnDestroy();
    }

    private void Bind(ISocialService? social)
    {
        if (ReferenceEquals(social, _bound))
            return;
        if (_bound != null)
        {
            _bound.Changed -= Redraw;
            _bound.PresenceChanged -= OnSomeone;
            _bound.ProfileChanged -= OnSomeone;
            JoinAskDesk.Current.Changed -= Redraw;
        }
        _bound = social;
        if (social != null)
        {
            social.Changed += Redraw;
            social.PresenceChanged += OnSomeone;
            social.ProfileChanged += OnSomeone;
            JoinAskDesk.Current.Changed += Redraw;
        }
        _dirty = true;
    }

    internal void Redraw() => _dirty = true;

    private void OnSomeone(string accountId)
    {
        _dirty = true;
        _faces.Forget(accountId);
        if (accountId == _personId)
            _person?.Stale();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!Built || !_shown || World == null)
            return;
        // a rect that was never laid out reports 100 by 100 for some reason, dont lay the page out with that - xlinka
        if (RectTransform?.ArrangedRect is { width: > 101f } rect && (rect.width != _laidFor.x || rect.height != _laidFor.y))
        {
            _laidFor = new float2(rect.width, rect.height);
            Lay();
        }
        StepSearch(World.Time.WallDelta);
        if (_listHost!.ActiveSelf.Value)
            _list!.Step();
        else if (_chatHost!.ActiveSelf.Value)
            _chats!.Step();
        else if (_personHost!.ActiveSelf.Value)
            _person?.Step();
        if (_dirty)
            Poll();
    }

    internal void Lay()
    {
        if (_side == null || _laidFor.x <= 1f)
            return;
        var offsets = SettingsUI.Rect(_side.Content);
        if (_sideAway is { } there)
            SettingsUI.SetOffsets(offsets, float2.Zero, there);
        _side.Layout(_laidFor.x, _laidFor.y);
        // under LowUnder, a phone on its side, there is no room for folded rows over a chat or a page
        // the way back is on the page then - xlinka
        bool low = _laidFor.y < LowUnder;
        if (low)
            _chats!.Layout(_laidFor.x - Side * 2f, low);
        bool away = low && _side.Folded && (_personId.Length > 0 || _borrowed != PeopleScreen.Part.Whole || ShowsChats && _chats!.Covers);
        _sideAway = away ? offsets.OffsetMax.Value : null;
        if (away)
            SettingsUI.SetOffsets(offsets, float2.Zero, float2.Zero);
        foreach (string part in SideParts)
        {
            if (Slot.FindChild(part, recursive: false) is { } slot)
                ListingStyle.SetActive(slot, !away);
        }
        _width = _laidFor.x - offsets.OffsetMin.Value.x - Side * 2f;
        float pad = low ? LowMargin : PadTop;
        float foot = (low ? LowMargin : Foot) + (_strip!.Shown ? SocialJoinStrip.Height + 8f : 0f);
        _head!.Layout(_width);
        // on a low page a running join takes the titles place, a list under a hundred units wont scroll - xlinka
        bool titled = !(low && _strip.Shown);
        ListingStyle.SetActive(_headSlot!, titled && _borrowed == PeopleScreen.Part.Whole);
        float top = titled ? pad + _head.Height + (low ? LowMargin : Gap) : pad;
        SettingsUI.SetOffsets(SettingsUI.Rect(_headSlot!), new float2(Side, -(pad + _head.Height)), new float2(-Side, -pad));
        foreach (var host in new[] { _listHost!, _chatHost!, _personHost! })
            SettingsUI.SetOffsets(SettingsUI.Rect(host), new float2(Side, foot), new float2(-Side, -top));
        SettingsUI.SetOffsets(SettingsUI.Rect(_borrowHost!), new float2(Side, foot), new float2(-Side, -pad));
        _chats!.Layout(_width, low);
        _person?.Layout(_width, _laidFor.y + offsets.OffsetMax.Value.y - top - foot);
        _dirty = true;
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    protected override void Poll()
    {
        if (_side == null || _head == null || World == null)
            return;
        var social = Engine.Current?.Social;
        Bind(social);
        if (_strip!.Step())
            Lay();
        if (_faces.Tick())
            _dirty = true;
        SocialInbox.Current.Want(World);
        if (SocialInbox.Current.Version != _inbox)
        {
            _inbox = SocialInbox.Current.Version;
            _dirty = true;
        }
        // which friends count as with you depends on the focused world
        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        if (!ReferenceEquals(focused, _focused))
        {
            _focused = focused;
            _dirty = true;
        }
        int worlds = WorldDirectory.Revision;
        if (worlds != _worlds)
        {
            _worlds = worlds;
            _dirty = true;
        }
        // ages like 3 min ago go stale by themselves
        _age += PollInterval;
        if (_age > WordsMove)
        {
            _age = 0f;
            _dirty = true;
        }
        // the chat in a window shows whether the friend can be invited, and that changes with who is here
        if ((_section == QuickMenu.SocialSection.Here || Rich && ShowsChats) && HereMoved() || WaitsForService(social))
            _dirty = true;
        if (!_dirty)
            return;
        _dirty = false;
        Count(social);
        PaintHead();
        if (_borrowed != PeopleScreen.Part.Whole)
            return;
        if (_personId.Length > 0)
        {
            _person?.Draw();
            PaintHead();
            return;
        }
        if (ShowsChats != _chatHost!.ActiveSelf.Value)
        {
            Turn(top: true);
            return;
        }
        if (_chatHost.ActiveSelf.Value)
        {
            _chats!.Draw();
            return;
        }
        bool keep = _keepPlace;
        _keepPlace = true;
        Draw(social, keep);
    }

    private void PaintHead()
    {
        if (_personId.Length > 0)
        {
            _head!.Set(_person?.NameShown ?? string.Empty, string.Empty, back: true, search: false);
            return;
        }
        string title = Searching ? SocialText.Found(_query).Resolve() : Rows[(int)_section].Word.Resolve();
        _head!.Set(title, string.Empty, back: Searching || _chatHost!.ActiveSelf.Value && _chats!.Covers);
    }

    private void Count(ISocialService? social)
    {
        int online = 0, waiting = 0;
        if (social is { IsReady: true })
        {
            foreach (var friend in social.Friends)
                online += PeopleFormat.IsOnline(friend.Presence?.Mode) ? 1 : 0;
            foreach (var request in social.Requests)
                waiting += request.Incoming ? 1 : 0;
            waiting += JoinAskDesk.Current.Waiting;
        }
        _side!.SetCount((int)QuickMenu.SocialSection.Where, online);
        _side.SetCount((int)QuickMenu.SocialSection.Friends, social?.Friends.Count);
        _side.SetCount((int)QuickMenu.SocialSection.Messages, social?.UnreadTotal);
        _side.SetCount((int)QuickMenu.SocialSection.Requests, waiting);
        _side.SetCount((int)QuickMenu.SocialSection.Here, HereWorld is { } world ? QuickMenu.PeopleIn(world) : 0);
    }

    internal void SignIn()
    {
        if (Dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            Dash?.TopBar?.Account?.OpenSignInDialog();
    }

    internal void Press(SocialEntry entry, SocialAct act)
    {
        if (act == SocialAct.Invite)
        {
            _people?.InviteShown();
            return;
        }
        if (act == SocialAct.Open)
        {
            Enter(entry.AccountId ?? string.Empty);
            return;
        }
        if (act is SocialAct.Join or SocialAct.WaitPlace)
            GoingTo(Engine.Current?.Social?.FindFriend(entry.AccountId ?? string.Empty)?.Presence?.SessionId);
        _desk.Press(entry, act);
    }

    private void PressPlace(SocialPlace place, SocialAct act)
    {
        if (act == SocialAct.Open)
        {
            if (place.World != null)
                Frame?.OpenWorld(place.World);
            return;
        }
        if (place.Way == null)
            return;
        GoingTo(place.Way.Presence?.SessionId);
        _desk.Refused.Remove(place.Way.UserId);
        if (act == SocialAct.WaitPlace)
            _desk.WaitPlace(place.Way.UserId, place.Session);
        else
            _desk.Join(place.Way.UserId);
    }

    // already open on this machine means an instant switch, so the menu closes with the press
    internal void GoingTo(string? session)
    {
        // a dash window doesnt block the view so it stays open
        if (Rich)
            return;
        if (FriendJoinAccess.OpenHere(session) != null)
            World?.RunInUpdates(1, QuickActions.CloseDash);
        else
            _strip?.Pressed(session);
    }
}
