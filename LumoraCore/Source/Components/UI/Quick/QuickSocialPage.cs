// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickSocialPage : QuickPage
{
    private const float HeadHeight = 32f;
    private const float WordsMove = 20f;

    private SocialDesk _desk = null!;
    private Text? _count;
    private SocialChip? _all;
    private Slot? _listHost;
    private SocialList? _list;
    private SocialJoinStrip? _strip;
    private ISocialService? _bound;
    private bool _dirty = true;
    private bool _shown;
    private float _age;
    private World? _focused;

    public override LocaleText Title => QuickLocale.TabFriends;

    internal SocialList? List => _list;
    internal SocialChip? AllChip => _all;
    internal SocialJoinStrip? Strip => _strip;
    public int OnlineShown { get; private set; }

    protected override void Build(Slot root, Dashboard dash)
    {
        _desk = new SocialDesk(this, Redraw);
        var head = Band(root, "Head", 0f, HeadHeight);
        head.AttachComponent<DrawBatchRoot>();
        var row = QuickCentre.Row(head, "Row", 8f, Helio.UI.Layout.MainAxisAlignment.Start);
        _count = QuickCentre.Word(row, "Count", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left);
        var spring = QuickCentre.Box(row, "Spring", 0f, 1f);
        spring.GetComponent<Helio.UI.Layout.LayoutElement>()!.FlexibleWidth.Value = 1f;
        _all = new SocialChip(dash, row, "All", _ => Menu?.OpenSocial(QuickMenu.SocialSection.Friends));
        _all.Set(new SocialDeed(SocialAct.Open, SocialText.SeeAll.Resolve(), null));

        _listHost = SettingsUI.Fill(root, "List", 0f, 8f, 0f, HeadHeight + 8f);
        _list = new SocialList(dash, _listHost, SocialCard.Small, Press, thinBar: true);
        _strip = new SocialJoinStrip(dash, SettingsUI.Child(root, "Joining", float2.Zero, new float2(1f, 0f), new float2(0f, 8f), new float2(0f, 8f + SocialJoinStrip.Height)));
    }

    private void Press(SocialEntry entry, SocialAct act)
    {
        if (act is SocialAct.Join or SocialAct.WaitPlace)
        {
            string? session = Engine.Current?.Social?.FindFriend(entry.AccountId ?? string.Empty)?.Presence?.SessionId;
            if (FriendJoinAccess.OpenHere(session) != null)
                World?.RunInUpdates(1, QuickActions.CloseDash);
            else
                _strip?.Pressed(session);
        }
        _desk.Press(entry, act);
    }

    private void Redraw() => _dirty = true;

    private void OnSomeone(string accountId) => _dirty = true;

    private void Bind(ISocialService? social)
    {
        if (ReferenceEquals(social, _bound))
            return;
        if (_bound != null)
        {
            _bound.Changed -= Redraw;
            _bound.PresenceChanged -= OnSomeone;
            _bound.ProfileChanged -= OnSomeone;
        }
        _bound = social;
        if (social != null)
        {
            social.Changed += Redraw;
            social.PresenceChanged += OnSomeone;
            social.ProfileChanged += OnSomeone;
        }
        _dirty = true;
    }

    public override void OnDestroy()
    {
        Bind(null);
        base.OnDestroy();
    }

    protected override void OnShown()
    {
        _shown = true;
        WorldDirectory.Wake();
        if (Engine.Current?.Social is { IsReady: true } social && Dash != null)
            QuickFaces.Of(Dash).FetchAhead(social);
    }

    protected override void OnHidden()
    {
        _shown = false;
        _strip?.Drop();
        _desk.Refused.Clear();
        _dirty = true;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!Built || !_shown)
            return;
        _list!.Step();
        if (_dirty)
            Poll();
    }

    protected override void Poll()
    {
        if (_list == null)
            return;
        var social = Engine.Current?.Social;
        Bind(social);
        if (_strip!.Step())
            SettingsUI.SetOffsets(SettingsUI.Rect(_listHost!), new float2(0f, _strip.Shown ? 8f + SocialJoinStrip.Height + 8f : 8f), new float2(0f, -(HeadHeight + 8f)));
        // which friends count as with you depends on the focused world
        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        if (!ReferenceEquals(focused, _focused))
        {
            _focused = focused;
            _dirty = true;
        }
        _age += PollInterval;
        if (_age > WordsMove)
        {
            _age = 0f;
            _dirty = true;
        }
        if (!_dirty)
            return;
        _dirty = false;

        bool signedIn = social?.SelfId != null;
        var online = new List<FriendInfo>();
        if (signedIn)
        {
            foreach (var friend in social!.Friends)
            {
                if (PeopleFormat.IsOnline(friend.Presence?.Mode))
                    online.Add(friend);
            }
            online.Sort(SocialPlaces.ByName);
        }
        OnlineShown = online.Count;
        ListingStyle.SetText(_count!, signedIn && online.Count > 0 ? SocialText.Online(online.Count).Resolve() : string.Empty);
        _all!.Show(signedIn);
        _all.Set(new SocialDeed(SocialAct.Open, SocialText.SeeAll.Resolve(), null));

        _list.Begin(keepPlace: true);
        if (!signedIn)
        {
            _list.Add(new SocialNoteItem("out", QuickLocale.SignedOut.Resolve()) { Icon = "avatar", Button = QuickLocale.SignIn.Resolve(), Press = SignIn });
        }
        else if (!social!.IsReady)
        {
            _list.Add(new SocialNoteItem("wait", PeopleLocale.Loading.Resolve()));
            _age = WordsMove;
        }
        else if (online.Count == 0)
        {
            bool none = social.Friends.Count == 0;
            _list.Add(new SocialNoteItem("nobody", (none ? SocialText.NoFriends : QuickLocale.NobodyOnline).Resolve())
            {
                Button = (none ? SocialText.Find : SocialText.All).Resolve(),
                Press = () => Menu?.OpenSocial(QuickMenu.SocialSection.Friends),
            });
        }
        foreach (var friend in online)
        {
            var line = new SocialCardsItem("on." + friend.UserId);
            line.People.Add(SocialPlaces.FriendEntry(social!, friend, _desk.Refused));
            _list.Add(line);
        }
        _list.End();
    }

    private void SignIn()
    {
        if (Dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            Dash?.TopBar?.Account?.OpenSignInDialog();
    }
}
