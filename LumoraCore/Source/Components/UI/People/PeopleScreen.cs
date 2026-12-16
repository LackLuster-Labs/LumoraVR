// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the friends page is the same one the simple menu shows, this screen only draws the
// pane that page borrows - xlinka
[ComponentCategory("Hidden")]
public sealed partial class PeopleScreen : WidgetScreen
{
    public const string KindNote = "pplnote";
    public const string KindLink = "ppllink";
    public const string KindProse = "pplprose";
    public const string KindFact = "pplfact";
    public const string KindDay = "pplday";
    public const string KindMessage = "pplmsg";
    public const string KindItemMessage = "pplitem";
    public const string KindInviteMessage = "pplinvite";
    public const string KindVoiceMessage = "pplvoice";
    public const string KindActions = "pplactions";
    public const string KindField = "pplfield";
    public const string KindSegment = "pplseg";
    public const string KindPicture = "pplpic";
    public const string KindLanguages = "ppllangs";
    public const string KindChoice = "pplchoice";
    public const string KindTiles = "ppltiles";
    public const string KindTyping = "ppltyping";
    public const string KindBioEdit = "pplbioedit";
    public const string KindPronouns = "pplpronouns";
    public const string KindReportCategory = "rptcategory";
    public const string KindReportPicture = "rptpicture";
    public const string KindReportSend = "rptsend";
    public const string KindReportThanks = "rptthanks";

    private const float ScrollbarGap = 6f;
    private const float BarRoom = DashScrollbar.Width * 0.5f + ScrollbarGap;

    private enum PaneView { Empty, Person, Pick, Report }

    private enum PersonTab { Profile, Chat, Edit }

    private enum PickPurpose { Picture, Banner, Item, Report }

    private enum LoadState { Idle, Loading, Loaded, Error }

    private readonly SettingsFonts _fonts = new();
    private PeopleRelay? _relay;
    private PeoplePictureCache? _pictures;

    private Slot? _personPane;

    private ISocialService? _bound;
    private bool? _signedSeen;
    private bool _localeHooked;
    private float _laidWidth = -1f;
    private bool _paneDirty = true;
    private bool _headerDirty = true;

    private ProfileInfo? _self;

    private readonly IInventorySource _inventory = new CloudInventorySource();

    private static ISocialService? Social => Engine.Current?.Social;

    // unread messages and the requests waiting on you
    public override int DockBadge
    {
        get
        {
            var social = Social;
            if (social == null || !social.IsReady)
                return 0;
            int count = social.UnreadTotal;
            var requests = social.Requests;
            for (int i = 0; i < requests.Count; i++)
            {
                if (requests[i].Incoming)
                    count++;
            }
            return count + JoinAskDesk.Current.Waiting;
        }
    }
    private static string? SelfId => Social?.SelfId;
    private static bool SignedIn => !string.IsNullOrEmpty(Social?.SelfId);

    public override void OnAwake()
    {
        base.OnAwake();
        Profiles.OpenRequested += OnOpenRequested;
    }

    public override void OnDestroy()
    {
        Profiles.OpenRequested -= OnOpenRequested;
        DropShot();
        DropVoice();
        Unbind();
        if (_localeHooked)
        {
            LocaleManager.Changed -= OnLocaleChanged;
            _localeHooked = false;
        }
        _pictures?.Clear();
        _pictures = null;
        base.OnDestroy();
    }

    protected override void OnShow()
    {
        base.OnShow();
        _paneDirty = true;
        _headerDirty = true;
        if (_pane == PaneView.Person && _personId.Length > 0)
            LoadProfile(_personId);
        if (!_lent)
            ShowPage();
        World?.RunInUpdates(2, () => _bodyBar?.Refresh());
    }

    protected override void OnHide()
    {
        base.OnHide();
        _page?.Hide();
        _chatVisible = false;
        DropVoice();
    }

    // raised from whichever world the name press landed in, so the work is queued onto this window's world
    private void OnOpenRequested(string accountId, PersonView view)
    {
        if (IsDestroyed || string.IsNullOrEmpty(accountId))
            return;
        var world = World;
        if (world == null)
            return;
        world.RunSynchronously(() =>
        {
            if (IsDestroyed)
                return;
            // a report still opens on this screen, the simple menu only has a page of its own for people
            if (view != PersonView.Report && Dashboard.Of(Slot) is { Simple: true, Quick: { } menu } dash)
            {
                if (UserspaceDashboard.LocalInstance is { } local && ReferenceEquals(local.Dashboard, dash) && !local.IsOpen.Value)
                    local.Open();
                if (view == PersonView.Chat)
                    menu.OpenChat(accountId);
                else
                    menu.OpenPerson(accountId);
                return;
            }
            ShowPerson(accountId, view);
        });
    }

    public void ShowPerson(string accountId, PersonView view = PersonView.Profile)
    {
        if (string.IsNullOrEmpty(accountId))
            return;
        var dash = Dashboard.Of(Slot);
        var local = UserspaceDashboard.LocalInstance;
        if (local != null && ReferenceEquals(local.Dashboard, dash) && !local.IsOpen.Value)
            local.Open();
        if (view == PersonView.Report && !SignedIn)
        {
            SignInFromBar();
            return;
        }
        if (ShowSimply(dash, accountId, view))
            return;
        if (dash != null)
            dash.SwitchTo(this);
        var page = Page;
        if (page == null)
            return;
        if (view == PersonView.Report)
            page.ShowReport(accountId);
        else if (view == PersonView.Chat || view == PersonView.Last && PeopleOpenOn.Chat && Social?.IsFriend(accountId) == true)
            page.ShowChat(accountId);
        else
            page.ShowPerson(accountId);
    }

    public void ShowFriends() => Page?.ShowSection(QuickMenu.SocialSection.Friends);

    public void ShowRequests() => Page?.ShowSection(QuickMenu.SocialSection.Requests);

    public void ShowBlocked() => Page?.ShowSection(QuickMenu.SocialSection.Blocked);

    private void OnLocaleChanged()
    {
        if (IsDestroyed)
            return;
        _paneDirty = true;
        RebuildHeaders();
    }

    // SERVICE

    private void BindSocial()
    {
        var social = Social;
        if (ReferenceEquals(social, _bound))
            return;
        Unbind();
        _bound = social;
        if (social != null)
        {
            social.Changed += OnSocialChanged;
            social.PresenceChanged += OnPresenceChanged;
            social.ProfileChanged += OnProfileChanged;
            social.MessageReceived += OnMessageReceived;
            social.MessagesRead += OnMessagesRead;
            social.Typing += OnTyping;
            social.MessageDeleted += OnMessageDeleted;
        }
        ForgetChatState();
        _self = null;
        _profiles.Clear();
        _paneDirty = true;
        _headerDirty = true;
    }

    private void Unbind()
    {
        var social = _bound;
        _bound = null;
        if (social == null)
            return;
        social.Changed -= OnSocialChanged;
        social.PresenceChanged -= OnPresenceChanged;
        social.ProfileChanged -= OnProfileChanged;
        social.MessageReceived -= OnMessageReceived;
        social.MessagesRead -= OnMessagesRead;
        social.Typing -= OnTyping;
        social.MessageDeleted -= OnMessageDeleted;
    }

    private void OnSocialChanged()
    {
        _headerDirty = true;
        if (_pane == PaneView.Person && _tab == PersonTab.Chat)
            _paneDirty = true;
    }

    private void OnPresenceChanged(string userId)
    {
        if (_pane == PaneView.Person && string.Equals(userId, _personId, StringComparison.Ordinal))
            _headerDirty = true;
    }

    private void OnProfileChanged(string userId)
    {
        _profiles.Remove(userId);
        if (string.Equals(userId, SelfId, StringComparison.Ordinal))
        {
            FollowOwnStatus();
            _headerDirty = true;
        }
        if (_pane == PaneView.Person && string.Equals(userId, _personId, StringComparison.Ordinal) && _tab != PersonTab.Edit)
            LoadProfile(userId);
    }

    // PER FRAME

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_personPane == null || Slot == null || !Slot.ActiveSelf.Value)
            return;

        BindSocial();

        bool signedIn = SignedIn;
        if (_signedSeen != signedIn)
        {
            _signedSeen = signedIn;
            if (!signedIn)
            {
                ResetPane();
                ForgetChatState();
            }
            _paneDirty = true;
            _headerDirty = true;
        }

        TickTyping();
        if (Shows == Part.Whole)
            return;
        float width = SettingsUI.Rect(_personPane).ArrangedRect.width;
        if (width > 1f && MathF.Abs(width - _laidWidth) > 0.5f)
        {
            _laidWidth = width;
            _paneDirty = true;
            _headerDirty = true;
        }
        if (_pictures != null && _pictures.Settle())
        {
            _body?.RefreshValues();
            _headerDirty = true;
        }
        if (_paneDirty)
        {
            _paneDirty = false;
            RebuildPane();
        }
        if (_headerDirty)
        {
            _headerDirty = false;
            BindHeader();
        }

        TickChat();
        TickVoice();
        TickHold();
        TickReport();
        TickInvites();
        TickPart();
        _bodyBar?.Refresh();
    }

    // BUILD

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        _fonts.Regular = _dashboard?.Font.Target;
        _fonts.Semibold = _dashboard?.FontSemibold.Target;
        _fonts.Bold = _dashboard?.FontBold.Target;

        var root = builder.Current;
        _relay = root.AttachComponent<PeopleRelay>();
        _relay.Screen = this;
        var pictureHost = root.AddSlot("Pictures");
        pictureHost.ActiveSelf.Value = false;
        _pictureHost = pictureHost;
        _pictures = new PeoplePictureCache(pictureHost);

        _personPane = SettingsUI.Fill(root, "Person");
        BuildPersonPane(_personPane);
        _personPane.ActiveSelf.Value = false;

        if (!_localeHooked)
        {
            LocaleManager.Changed += OnLocaleChanged;
            _localeHooked = true;
        }
    }

    private ListingStyle HouseStyle() => new()
    {
        Font = _fonts.Body,
        CornerRadius = DashTheme.RadiusControl,
        RowHeight = SettingsMetrics.RowHeight,
        RowSpacing = 6f,
        RowFill = DashTheme.Surface,
        RowBorder = DashTheme.Outline,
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

    private ListingTemplateMapper Templates()
    {
        var templates = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        var note = new PeopleNoteTemplate(_fonts);
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.MapKind(KindNote, note);
        templates.MapKind(KindLink, new PeopleLinkTemplate(_fonts, _relay!));
        templates.MapKind(KindDay, new PeopleDayTemplate(_fonts));
        var deleteIcon = _dashboard?.IconProvider("trash");
        templates.MapKind(KindMessage, new PeopleMessageTemplate(_fonts, _relay!, deleteIcon));
        var typing = new PeopleTypingTemplate();
        _typingDots.Add(typing);
        templates.MapKind(KindTyping, typing);
        templates.MapKind(KindItemMessage, new PeopleItemMessageTemplate(_fonts, _relay!, _pictures!, deleteIcon, name => _dashboard?.IconProvider(name)));
        templates.MapKind(KindInviteMessage, new PeopleInviteTemplate(_fonts, _relay!, _pictures!, deleteIcon));
        var voice = new PeopleVoiceTemplate(_fonts, _relay!, deleteIcon, _dashboard?.IconProvider("media-play"));
        _voiceTemplates.Add(voice);
        templates.MapKind(KindVoiceMessage, voice);
        templates.MapKind(KindActions, new PeopleActionsTemplate(_fonts, _relay!));
        templates.MapKind(KindField, new PeopleFieldTemplate(_fonts));
        templates.MapKind(KindSegment, new PeopleSegmentTemplate(_fonts, _relay!));
        templates.MapKind(KindPicture, new PeoplePictureTemplate(_fonts, _relay!, _pictures!));
        templates.MapKind(KindLanguages, new PeopleLanguagesTemplate(_fonts, _relay!));
        templates.MapKind(KindChoice, new PeopleChoiceTemplate(_fonts, _relay!));
        templates.MapKind(KindBioEdit, new PeopleBioEditTemplate(_fonts));
        templates.MapKind(KindPronouns, new PeoplePronounsTemplate(_fonts, _relay!));
        templates.MapKind(KindTiles, new PeopleTileRowTemplate(_fonts, _relay!.Register, _pictures!,
            _dashboard?.IconProvider("files"), _dashboard?.IconProvider("back"), name => _dashboard?.IconProvider(name)));
        templates.MapKind(KindReportCategory, new ReportCategoriesTemplate(_fonts, _relay!));
        templates.MapKind(KindReportPicture, new ReportPictureTemplate(_fonts, _relay!, _dashboard?.IconProvider("camera")));
        templates.MapKind(KindReportSend, new ReportSendTemplate(_fonts, _relay!));
        templates.MapKind(KindReportThanks, new ReportThanksTemplate(_fonts, _relay!, _dashboard?.IconProvider("check")));
        templates.Fallback(note);
        return templates;
    }

    private void SignInFromBar()
    {
        var dash = Dashboard.Of(Slot);
        if (dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
    }

    // HELPERS

    private static void OnUi(World? world, Action action) => world?.RunInUpdates(0, action);

    private string RelationOf(string userId, string? fetched = null)
    {
        var social = Social;
        if (social == null)
            return fetched ?? SocialRelations.None;
        if (string.Equals(userId, social.SelfId, StringComparison.Ordinal))
            return SocialRelations.Self;
        if (social.IsBlocked(userId))
            return SocialRelations.Blocked;
        if (social.IsFriend(userId))
            return SocialRelations.Friend;
        var request = RequestWith(userId);
        if (request != null)
            return request.Incoming ? SocialRelations.RequestReceived : SocialRelations.RequestSent;
        if (!social.IsReady && fetched != null)
            return fetched;
        return SocialRelations.None;
    }

    private FriendRequestInfo? RequestWith(string userId)
    {
        var social = Social;
        if (social == null)
            return null;
        for (int i = 0; i < social.Requests.Count; i++)
        {
            if (string.Equals(social.Requests[i].OtherId, userId, StringComparison.Ordinal))
                return social.Requests[i];
        }
        return null;
    }
}
