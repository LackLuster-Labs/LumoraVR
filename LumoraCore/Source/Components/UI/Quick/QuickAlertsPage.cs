// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

// used twice, the Alerts tab of the small menu and the drop-down under the bell of the big one
// so it lays out to whatever width it gets
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class QuickAlertsPage : QuickPage
{
    private const float WordsMove = 15f;

    private SocialDesk _desk = null!;
    private SocialList? _list;
    private SocialJoinStrip? _strip;
    private Slot? _listHost;
    private ISocialService? _bound;
    private bool _dirty = true;
    private bool _shown;
    private int _inbox = -1;
    private float _age;

    public override LocaleText Title => QuickLocale.TabAlerts;

    internal SocialList? List => _list;
    internal SocialJoinStrip? Strip => _strip;
    public int AlertsShown { get; private set; }

    protected override void Build(Slot root, Dashboard dash)
    {
        _desk = new SocialDesk(this, Redraw);
        _listHost = SettingsUI.Fill(root, "List", 0f, 8f, 0f, 0f);
        _list = new SocialList(dash, _listHost, SocialCard.Small, Press, thinBar: true);
        _strip = new SocialJoinStrip(dash, SettingsUI.Child(root, "Joining", float2.Zero, new float2(1f, 0f), new float2(0f, 8f), new float2(0f, 8f + SocialJoinStrip.Height)));
    }

    private void Press(SocialEntry entry, SocialAct act)
    {
        if (act == SocialAct.JoinInvite)
        {
            string? session = entry.Message?.Invite?.SessionId;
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
            JoinAskDesk.Current.Changed -= Redraw;
        }
        _bound = social;
        if (social != null)
        {
            social.Changed += Redraw;
            social.PresenceChanged += OnSomeone;
            JoinAskDesk.Current.Changed += Redraw;
        }
        _dirty = true;
    }

    public override void OnDestroy()
    {
        Bind(null);
        base.OnDestroy();
    }

    protected override void OnShown() => _shown = true;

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
        if (_list == null || World == null)
            return;
        var social = Engine.Current?.Social;
        Bind(social);
        if (_strip!.Step())
            SettingsUI.SetOffsets(SettingsUI.Rect(_listHost!), new float2(0f, _strip.Shown ? 8f + SocialJoinStrip.Height + 8f : 8f), float2.Zero);
        var inbox = SocialInbox.Current;
        inbox.Want(World);
        if (inbox.Version != _inbox)
        {
            _inbox = inbox.Version;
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

        _list.Begin(keepPlace: true);
        AlertsShown = 0;
        if (social?.SelfId == null)
        {
            _list.Add(new SocialNoteItem("out", SocialText.SignedOut.Resolve()) { Icon = "bell", Button = QuickLocale.SignIn.Resolve(), Press = SignIn });
        }
        else if (!social.IsReady)
        {
            _list.Add(new SocialNoteItem("wait", PeopleLocale.Loading.Resolve()) { Icon = "bell" });
            _age = WordsMove;
        }
        else
        {
            foreach (var (entry, at) in SocialAlerts.Read(social))
            {
                _list.Add(new SocialAlertItem(_desk.Say(entry), WhenOf(at)));
                AlertsShown++;
            }
            if (AlertsShown == 0)
                _list.Add(new SocialNoteItem("quiet", SocialText.QuietLine.Resolve()) { Icon = "bell" });
        }
        _list.End();
    }

    private static string WhenOf(DateTime at)
    {
        var utc = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at;
        return DateTime.UtcNow - utc < TimeSpan.FromHours(24) ? PeopleFormat.Ago(at) : SocialInbox.When(at);
    }

    private void SignIn()
    {
        if (Dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            Dash?.TopBar?.Account?.OpenSignInDialog();
    }
}
