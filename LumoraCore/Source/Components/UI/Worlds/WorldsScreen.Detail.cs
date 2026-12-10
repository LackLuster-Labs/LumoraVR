// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// a world's page, its picture, who made it, its labels and device, what it's about, then every live session laid out
// with who's in it. the big button always says where it goes, never a session picked behind your back -xlinka
public sealed partial class WorldsScreen
{
    private static readonly LocaleText DetailLoading = "Worlds.Published.Detail.Loading".AsLocale("Loading this world…");
    private static readonly LocaleText DetailHiddenBy = "Worlds.Published.Detail.Hidden".AsLocale("Hidden by staff: {0}");
    private static readonly LocaleText NoLongerHosted = "Worlds.Detail.NoLongerHosted".AsLocale("This world is no longer being hosted.");
    private static readonly LocaleText YouAreHere = "Worlds.Detail.YouAreHere".AsLocale("You are here");
    private static readonly LocaleText OpenFact = "Worlds.Detail.Open".AsLocale("Open");
    private static readonly LocaleText GoThere = "Worlds.Detail.GoThere".AsLocale("Go to this world");
    private static readonly LocaleText LoadingWord = "Worlds.Open.Loading".AsLocale("Loading");
    private static readonly LocaleText NobodyHosting = "Worlds.Detail.NobodyHosting".AsLocale("Nobody is hosting it now");
    private static readonly LocaleText NewSessionLabel = "Worlds.Detail.NewSession".AsLocale("New session…");
    private static readonly LocaleText SaveLabel = "Worlds.Detail.Save".AsLocale("Save");
    private static readonly LocaleText SavedLabel = "Worlds.Detail.Saved".AsLocale("Saved");
    private static readonly LocaleText GetOrbLabel = "Worlds.Detail.GetOrb".AsLocale("Get orb");
    private static readonly LocaleText DropPortalLabel = "Worlds.Orb.Menu.Portal".AsLocale("Open a portal");
    private static readonly LocaleText ManageLabel = "Worlds.Published.Manage".AsLocale("Manage");
    private static readonly LocaleText PublishLabel = "Worlds.Published.Publish".AsLocale("Publish");
    private static readonly LocaleText CloseLabel = "Worlds.Close.Button".AsLocale("Close");
    private static readonly LocaleText SourcePublished = "Worlds.Published.Source".AsLocale("Published");
    private static readonly LocaleText BadgeFeatured = "Worlds.Published.Badge.Featured".AsLocale("Featured");
    private static readonly LocaleText NothingToLink = "Worlds.Link.Nothing".AsLocale("Nothing to link to.");
    private static readonly LocaleText ThatWorld = "Worlds.Link.ThatWorld".AsLocale("that world");
    private static readonly LocaleText LinkRefused = "Worlds.Link.Refused".AsLocale("refused");
    private static readonly LocaleText ListUpdates = "Worlds.Detail.ListLive".AsLocale("Follows the sessions as they change");
    private static readonly LocaleText HostingWord = "Worlds.Published.Hosting".AsLocale("Opening '{0}'…");
    private static readonly LocaleText DeviceStandaloneLong = "Worlds.Device.Standalone".AsLocale("Works on standalone");
    private static readonly LocaleText DevicePcLong = "Worlds.Device.Pc".AsLocale("PC only");

    private static LocaleText JoinWhose(string host) => "Worlds.Detail.JoinWhose".AsLocale("Join {0}'s session", host);
    private static LocaleText WaitWhose(string host) => "Worlds.Detail.WaitWhose".AsLocale("Wait for a place in {0}'s session", host);
    private static LocaleText StartAccess(string access) => "Worlds.Detail.StartAccess".AsLocale(
        "{0, select, Private {Start a new private session} LAN {Start a new session on this network} Contacts {Start a new session for your friends} ContactsPlus {Start a new session for your friends} RegisteredUsers {Start a new session for signed-in people} other {Start a new open session}}",
        access);
    private static LocaleText SessionsHeading(int count) => "Worlds.Detail.SessionsCount".AsLocale("SESSIONS · {0}", count);
    private static LocaleText Updated(string ago) => "Worlds.Detail.Updated".AsLocale("last change {0}", ago);
    private static LocaleText ByLine(string owner) => "Worlds.Published.Detail.By".AsLocale("By {0}", owner);
    private static LocaleText VersionFact(int number) => "Worlds.Published.Detail.Version".AsLocale("version {0}", number);
    private static LocaleText LikesFact(long likes) => "Worlds.Detail.Likes".AsLocale("{0, plural, one {# like} other {# likes}}", likes);
    private static LocaleText EditedFact(string ago) => "Worlds.Detail.Edited".AsLocale("updated {0}", ago);
    private static LocaleText LinkHint(string reason) => "Worlds.Link.Hint".AsLocale("Orb and portal: {0}", reason);
    private static LocaleText LinkPlaced(string what, in LocaleText label)
        => "Worlds.Link.Placed".AsLocale("{0, select, orb {Orb} other {Portal}} for '{1}' is in front of you.", what, label);
    private static LocaleText LinkFailed(string what, in LocaleText reason)
        => "Worlds.Link.Failed".AsLocale("Couldn't place that {0, select, orb {orb} other {portal}}: {1}.", what, reason);

    private Slot _detailPage = null!;
    private Slot _detailContent = null!;
    private ScrollContentSizer _detailSizer = null!;
    private DashScrollbar _detailScrollbar = null!;
    private WorldDetailFriends _detailFriends = null!;
    private Slot _heroFrame = null!;
    private ArtBlock _heroArt = null!;
    private Slot _detailInfo = null!;
    private ChipFlow _detailChips = null!;
    private Slot _detailByRow = null!;
    private Text _detailBy = null!;
    private ProfileLink _detailByLink = null!;
    private Text _detailFacts = null!;
    private Slot _detailDescriptionRow = null!;
    private Text _detailDescription = null!;
    private Slot _detailTags = null!;
    private string _detailTagsKey = string.Empty;
    private PillButton _primary = null!;
    private PillButton _newSession = null!;
    private PillButton _save = null!;
    private PillButton _orb = null!;
    private PillButton _portal = null!;
    private PillButton _manage = null!;
    private PillButton _publish = null!;
    private PillButton _report = null!;
    private PillButton _close = null!;
    private Slot _linkHintRow = null!;
    private Text _linkHint = null!;
    private SaveToListPanel _savePanel = null!;
    private WorldReportForm _reportForm = null!;
    private WorldDetailPeople _detailPeople = null!;
    private Slot _sessionsHeader = null!;
    private Text _sessionsTitle = null!;
    private Text _sessionsNote = null!;
    private SessionList _sessions = null!;
    private float _detailWidth;

    private DetailKind _detailKind;
    private string _detailKey = string.Empty;
    private string _detailWorldId = string.Empty;
    private PublishedWorldInfo? _detailWorld;
    private string? _detailRefusal;
    private int _detailTicket;
    private bool _hosting;
    private Action? _primaryAction;
    private Action? _closeAction;
    private Action? _orbAction;
    private Action? _portalAction;

    private void BuildDetailPage(Slot pages)
    {
        _detailPage = BrowserParts.Child(pages, "Detail");
        var body = ScrollBody(_detailPage);
        _detailContent = body.Content;
        _detailSizer = body.Sizer;
        _detailScrollbar = body.Bar;

        _detailFriends = new WorldDetailFriends(_parts, _detailContent, _faces);

        var heroRow = _detailContent.AddSlot("Hero");
        heroRow.AttachComponent<RectTransform>();
        var heroLayout = heroRow.AttachComponent<WrapLayout>();
        heroLayout.Spacing.Value = DashTheme.GapLarge;
        heroLayout.LineSpacing.Value = DashTheme.GapLarge;
        heroLayout.RowAlignment.Value = LayoutAlignment.Start;

        _heroFrame = heroRow.AddSlot("Image");
        _heroFrame.AttachComponent<RectTransform>();
        _heroFrame.AttachComponent<DrawBatchRoot>();
        BrowserParts.Size(_heroFrame, 320f, 180f);
        // ring not overlay, a transparent-fill outline panel floods instead of outlining, see WorldCard.FrameThickness
        BrowserParts.Panel(_heroFrame, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, 2f);
        _heroArt = new ArtBlock(_parts, _heroFrame, DashTheme.RadiusCard - 2f, 74f, 2f);

        _detailInfo = heroRow.AddSlot("Info");
        _detailInfo.AttachComponent<RectTransform>();
        var infoLayout = _detailInfo.AttachComponent<VerticalLayout>();
        infoLayout.Spacing.Value = DashTheme.Gap;
        infoLayout.StretchWidth.Value = true;
        infoLayout.StretchHeight.Value = false;
        // columns priority, attached after it. a higher priority takes both axes and the column measures 0 fucking tall -xlinka
        var infoSize = BrowserParts.Flex(_detailInfo, 0f, 0f);
        infoSize.MinWidth.Value = infoSize.PreferredWidth.Value = 440f;
        infoSize.Precedence.Value = 0;

        _detailChips = new ChipFlow(_parts, _detailInfo, "Chips");

        var by = _detailInfo.AddSlot("By");
        _detailByRow = by;
        by.AttachComponent<RectTransform>();
        BrowserParts.Height(by, 20f);
        _detailBy = _parts.Label(by, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold);
        _detailByLink = ProfileLink.On(_detailBy);

        var facts = _detailInfo.AddSlot("Facts");
        facts.AttachComponent<RectTransform>();
        BrowserParts.Height(facts, 34f);
        _detailFacts = _parts.Label(facts, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular, wrap: true);

        _detailDescriptionRow = _detailInfo.AddSlot("Description");
        _detailDescriptionRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_detailDescriptionRow, 56f);
        _detailDescription = _parts.Label(_detailDescriptionRow, string.Empty, DashTheme.FontBody, DashTheme.TextDim,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Left, wrap: true);

        _detailTags = _detailInfo.AddSlot("Tags");
        _detailTags.AttachComponent<RectTransform>();
        var tagWrap = _detailTags.AttachComponent<WrapLayout>();
        tagWrap.Spacing.Value = PillGap;
        tagWrap.LineSpacing.Value = PillGap;
        tagWrap.RowAlignment.Value = LayoutAlignment.Start;
        _detailTags.ActiveSelf.Value = false;

        var actions = _detailInfo.AddSlot("Actions");
        actions.AttachComponent<RectTransform>();
        var actionLayout = actions.AttachComponent<WrapLayout>();
        actionLayout.Spacing.Value = DashTheme.Gap;
        actionLayout.LineSpacing.Value = DashTheme.Gap;
        actionLayout.RowAlignment.Value = LayoutAlignment.Start;
        PillButton Action(string name, float width, Action press)
        {
            var pill = _parts.AddButton(actions, name, width, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, press);
            pill.Text.Size.Value = DashTheme.FontBody;
            return pill;
        }
        _primary = Action("Primary", 260f, () => _primaryAction?.Invoke());
        _newSession = Keyed(Action(NewSessionLabel.Resolve(), 136f, HostDetailWorldAs), NewSessionLabel);
        _save = Action(SaveLabel.Resolve(), 92f, ToggleSave);
        _orb = Keyed(Action(GetOrbLabel.Resolve(), 104f, () => _orbAction?.Invoke()), GetOrbLabel);
        _portal = Keyed(Action(DropPortalLabel.Resolve(), 124f, () => _portalAction?.Invoke()), DropPortalLabel);
        _manage = Keyed(Action(ManageLabel.Resolve(), 104f, ManageDetailWorld), ManageLabel);
        _publish = Keyed(Action(PublishLabel.Resolve(), 104f, PublishDetailWorld), PublishLabel);
        _report = Keyed(Action(WorldReportForm.Report.Resolve(), 96f, ToggleReport), WorldReportForm.Report);
        _close = Keyed(Action(CloseLabel.Resolve(), 96f, () => _closeAction?.Invoke()), CloseLabel);
        ActionPaint.Soft(_newSession, ActionColour.Host);
        ActionPaint.Soft(_save, ActionColour.Keep);
        // an orb has no action colour of its own, so it stays plain rather than borrow one
        ActionPaint.Plain(_orb);
        ActionPaint.Soft(_portal, ActionColour.Portal);
        ActionPaint.Soft(_manage, ActionColour.Publish);
        ActionPaint.Soft(_publish, ActionColour.Publish);
        ActionPaint.Soft(_report, ActionColour.Report);
        ActionPaint.Danger(_close);

        _linkHintRow = _detailInfo.AddSlot("LinkHint");
        _linkHintRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_linkHintRow, 36f);
        _linkHint = _parts.Label(_linkHintRow, string.Empty, DashTheme.FontSmall, DashTheme.Warning, BrowserParts.Weight.Regular, wrap: true);
        _linkHintRow.ActiveSelf.Value = false;

        _savePanel = new SaveToListPanel(this, _parts, _detailContent, () =>
        {
            _detailSizer.Invalidate();
            MarkDirty();
        });
        _reportForm = new WorldReportForm(this, _parts, _detailContent, () =>
        {
            _detailSizer.Invalidate();
            MarkDirty();
        });
        _detailPeople = new WorldDetailPeople(_parts, _detailContent);

        _sessionsHeader = _detailContent.AddSlot("SessionsHeader");
        _sessionsHeader.AttachComponent<RectTransform>();
        BrowserParts.Height(_sessionsHeader, SectionHeaderHeight);
        var headerRow = _sessionsHeader.AttachComponent<HorizontalLayout>();
        headerRow.Spacing.Value = DashTheme.GapLarge;
        headerRow.StretchWidth.Value = false;
        headerRow.StretchHeight.Value = true;
        var titleSlot = _sessionsHeader.AddSlot("Title");
        titleSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(titleSlot, 150f, SectionHeaderHeight);
        _sessionsTitle = _parts.Label(titleSlot, SessionsHeading(0).Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold);
        var noteSlot = _sessionsHeader.AddSlot("Note");
        noteSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(noteSlot, 1f, 1f);
        _sessionsNote = _parts.Label(noteSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        _sessions = new SessionList(_parts, _detailContent, _faces);
        _sessions.Pressed = JoinSessionPressed;

        _detailPage.ActiveSelf.Value = false;
    }

    private void LeaveDetail()
    {
        _detailKind = DetailKind.None;
        _detailKey = string.Empty;
        _detailWorldId = string.Empty;
        _sessions?.Clear();
        _savePanel?.Close();
        _reportForm?.Close();
    }

    private void ShowDetail()
    {
        if (_focus != FieldFocus.None)
            SetFieldFocus(FieldFocus.None);
        _page = Page.Detail;
        ApplyPageVisibility();
        _dataDirty = true;
        MarkDirty();
    }

    private void OpenPublishedDetail(string worldId)
    {
        LeaveDetail();
        _detailKind = DetailKind.Published;
        _detailWorldId = worldId;
        _detailKey = "pub|" + worldId;
        _detailWorld = WorldDirectory.Cached(worldId) ?? _feed.Find(worldId) ?? PublishedWorldLookup.Read(worldId)?.World;
        _detailRefusal = null;
        AskDetailWorld(worldId, fresh: false);
        ShowDetail();
    }

    private void OpenLiveDetail(string groupKey)
    {
        // an L- or W- id may be a published world's after all
        if (groupKey.StartsWith("id:W-", StringComparison.Ordinal))
        {
            OpenPublishedDetail(groupKey.Substring(3));
            return;
        }
        LeaveDetail();
        _detailKind = DetailKind.Live;
        _detailKey = groupKey;
        ShowDetail();
    }

    private void OpenOpenDetail(string key)
    {
        LeaveDetail();
        _detailKind = DetailKind.Open;
        _detailKey = key;
        ShowDetail();
    }

    private void AskDetailWorld(string worldId, bool fresh)
    {
        int ticket = ++_detailTicket;
        StartTask(async () =>
        {
            var read = await WorldDirectory.GetWorldAsync(worldId, fresh);
            await WorldContext.ToWorld();
            if (ticket != _detailTicket || IsDestroyed)
                return;
            if (read.Ok && read.World != null)
            {
                _detailWorld = read.World;
                _detailRefusal = null;
                PublishedWorldLookup.Remember(read.World);
            }
            else if (read.Error is not ("unreachable" or null))
            {
                _detailWorld = null;
                _detailRefusal = PublishedWorldWords.Problem(read.Error, null);
            }
            _dataDirty = true;
            MarkDirty();
        });
    }

    private void FitDetail()
    {
        float width = SettingsUI.Rect(_detailContent).ArrangedRect.width;
        if (width > LaidOutViewportFloor && MathF.Abs(width - _detailWidth) > .5f)
        {
            _detailWidth = width;
            float imageWidth = MathF.Min(320f, width);
            BrowserParts.Size(_heroFrame, imageWidth, imageWidth * 9f / 16f);
            float infoWidth = width >= 720f ? width - imageWidth - DashTheme.GapLarge - 4f : width;
            var size = _detailInfo.GetComponent<LayoutElement>()!;
            size.MinWidth.Value = size.PreferredWidth.Value = infoWidth;
            _detailSizer.Invalidate();
        }
        _detailScrollbar.Refresh();
    }

    private void SyncDetail()
    {
        switch (_detailKind)
        {
            case DetailKind.Live: SyncLiveDetail(); break;
            case DetailKind.Open: SyncOpenDetail(); break;
            case DetailKind.Published: SyncPublishedDetail(); break;
        }
        if (_savePanel.Sync())
            _detailSizer.Invalidate();
    }

    private void HideWorldActions()
    {
        _newSession.SetActive(false);
        _save.SetActive(false);
        _manage.SetActive(false);
        _report.SetActive(false);
        _publish.SetActive(false);
        _close.SetActive(false);
    }

    private void SetDescription(string? description)
    {
        BrowserParts.SetActive(_detailDescriptionRow, !string.IsNullOrWhiteSpace(description));
        BrowserParts.SetText(_detailDescription, description ?? string.Empty);
    }

    private void SetBy(string? name, string? userId)
    {
        BrowserParts.SetActive(_detailByRow, !string.IsNullOrEmpty(name));
        BrowserParts.SetText(_detailBy, string.IsNullOrEmpty(name) ? string.Empty : ByLine(name!).Resolve());
        _detailByLink.Bind(userId ?? string.Empty, DashTheme.Text);
    }

    // tags as pills, a press searches for it
    private void SetTags(IReadOnlyList<string>? tags)
    {
        string key = tags == null ? string.Empty : string.Join(",", tags);
        if (key == _detailTagsKey)
            return;
        _detailTagsKey = key;
        _detailTags.DestroyChildren();
        if (tags != null)
        {
            foreach (var tag in tags)
            {
                string word = WorldTagWords.Label(tag);
                string captured = tag;
                var pill = _parts.AddButton(_detailTags, "#" + word, SessionOptionsForm.PillWidth("#" + word), 26f, DashTheme.AccentSoft,
                    DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, () => SearchTag(captured));
                pill.Text.Size.Value = DashTheme.FontLabel;
            }
        }
        BrowserParts.SetActive(_detailTags, tags is { Count: > 0 });
        _detailSizer.Invalidate();
        _structural = true;
    }

    private void SearchTag(string tag)
    {
        ResetSearch();
        _query = tag;
        UpdateQueryLabel();
        SelectPlace(Place.Search);
    }

    private void ApplyChips(PublishedWorldInfo? info, WorldMode? mode, string? source, int people, int capacity, bool mature)
    {
        var chips = new List<(string, color, color)>(8);
        if (mature)
            chips.Add((WorldCard.MatureWord.Resolve(), WorldCard.MatureFill, DashTheme.OnAccent));
        if (info != null)
        {
            foreach (var label in info.Labels)
                chips.Add((WorldBrowsingWords.Label(label), WorldCard.LabelFill, DashTheme.TextOnLight));
        }
        if (mode.HasValue)
        {
            var tint = DashTheme.ModeTint(mode.Value);
            chips.Add((WorldsLocale.Mode(mode.Value).Resolve(), new color(tint.r, tint.g, tint.b, 0.85f), DashTheme.OnAccent));
        }
        if (info != null && info.Platform.Length > 0)
            chips.Add(((info.Platform == WorldPlatforms.Standalone ? DeviceStandaloneLong : DevicePcLong).Resolve(), DashTheme.Field, DashTheme.Text));
        if (!string.IsNullOrEmpty(source))
            chips.Add((source!, DashTheme.Field, DashTheme.TextDim));
        if (capacity > 0)
            chips.Add((WorldsLocale.SessionUsers(people, capacity).Resolve(), DashTheme.Field, DashTheme.TextDim));
        _detailChips.Apply(chips);
    }

    // the sessions part, the same for a published world and one only known live
    private void ApplySessions(IReadOnlyList<LiveSession> sessions)
    {
        BrowserParts.SetActive(_sessionsHeader, true);
        _sessions.SetActive(true);
        BrowserParts.SetText(_sessionsTitle, SessionsHeading(sessions.Count).Resolve());
        BrowserParts.SetText(_sessionsNote, sessions.Count > 0
            ? ListUpdates.Resolve() + " · " + Updated(SessionRow.Ago(DateTime.UtcNow - _revisionAt)).Resolve()
            : string.Empty);
        if (_sessions.Apply(sessions, WorldDirectory.CanJoin, ShownNames, _facesLanded))
        {
            _detailSizer.Invalidate();
            _structural = true;
        }
    }

    // the people a listing names, less friends who keep where they are to themselves
    private IReadOnlyList<string> ShownNames(LiveSession session)
    {
        var social = Lumora.Core.Engine.Current?.Social;
        var names = session.Entry.UserList;
        var shown = new List<string>(names.Count);
        foreach (var name in names)
        {
            if (IsHiddenFriend(social, session.Friends, name))
                continue;
            shown.Add(name);
        }
        return shown;
    }

    private static bool IsHiddenFriend(ISocialService? social, IReadOnlyList<FriendInfo> here, string name)
    {
        if (social == null)
            return false;
        for (int i = 0; i < here.Count; i++)
        {
            if (string.Equals(here[i].Username, name, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        foreach (var friend in social.Friends)
        {
            if (string.Equals(friend.Username, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // the session a press should go to, a friend's with room, else the busiest with room. never a full one
    private static LiveSession? BestJoinable(IReadOnlyList<LiveSession> sessions)
    {
        LiveSession? best = null;
        foreach (var session in sessions)
        {
            if (!session.HasSpace || session.IsOpenHere || WorldDirectory.CanJoin(session) != JoinBlock.None)
                continue;
            if (best == null || session.Friends.Count > best.Friends.Count
                || session.Friends.Count == best.Friends.Count && session.People > best.People)
                best = session;
        }
        return best;
    }

    private static LiveSession? Busiest(IReadOnlyList<LiveSession> sessions)
    {
        LiveSession? best = null;
        foreach (var session in sessions)
        {
            if (best == null || session.People > best.People)
                best = session;
        }
        return best;
    }

    private int _primaryHue = -1;

    private void PaintPrimary(string label, int slot, bool solid, bool enabled, Action? press)
    {
        _primaryAction = press;
        _primaryHue = slot;
        _primary.SetActive(true);
        _primary.SetLabel(label);
        if (solid)
            ActionPaint.Solid(_primary, slot);
        else
            ActionPaint.Soft(_primary, slot);
        _primary.SetEnabled(enabled);
        float width = MathF.Max(132f, label.Length * 7.4f + 32f);
        var element = _primary.Root.GetComponent<LayoutElement>();
        if (element != null && MathF.Abs(element.PreferredWidth.Value - width) > 0.5f)
            BrowserParts.Size(_primary.Root, width, DashTheme.ControlHeight);
    }

    private string HostName(LiveSession session)
        => string.IsNullOrEmpty(session.HostName) ? UnnamedWorld.Resolve() : session.HostName;

    private void SyncPublishedDetail()
    {
        string worldId = _detailWorldId;
        var info = _detailWorld is { } known && known.Id == worldId ? known : WorldDirectory.Cached(worldId);
        if (info != null)
            _detailWorld = info;
        var live = WorldDirectory.LiveOf(worldId);
        var openHere = PublishedWorldDoor.OpenHere(worldId);

        string name = info?.Name ?? (live.Sessions.Count > 0 ? live.Sessions[0].Name : string.Empty);
        BrowserParts.SetText(_backName, BrowserParts.Truncate(name, 36));
        var mode = ModeOf(info?.ModeLock ?? info?.Version?.Mode);
        _heroArt.SetPlaceholder(mode, name);
        _heroArt.SetTexture(string.IsNullOrEmpty(info?.ThumbnailHash) && live.Sessions.Count > 0
            ? OfferThumbnail("live|" + live.Sessions[0].SessionId, live.Sessions[0].ThumbnailBase64, live.Sessions[0].ThumbnailUrl)
            : OfferHash(_detailKey, info?.ThumbnailHash));

        ApplyChips(info, mode, info?.Featured == true ? BadgeFeatured.Resolve() : SourcePublished.Resolve(), live.People, live.Capacity,
            info?.Mature == true);
        SetBy(info?.OwnerName, info is { OwnerIsGroup: false } ? info.OwnerId : null);
        SetDescription(info?.Description);
        SetTags(info?.Tags);
        _detailFriends.Apply(live.Friends, _facesLanded);
        BrowserParts.SetText(_detailFacts, PublishedFacts(info));
        _detailPeople.ApplyListed(Array.Empty<string>(), 0);
        BrowserParts.SetActive(_detailPeople.Root, false);
        ApplySessions(live.Sessions);

        HideWorldActions();
        if (openHere != null)
        {
            var captured = openHere;
            bool focused = ReferenceEquals(openHere, Manager?.FocusedWorld);
            PaintPrimary((focused ? YouAreHere : GoThere).Resolve(), ActionColour.Focus, true, !focused, () => FocusWorld(captured));
        }
        else if (BestJoinable(live.Sessions) is { } pick)
            PaintPrimary(JoinWhose(HostName(pick)).Resolve(), ActionColour.Join, true, true, () => JoinSessionPressed(pick));
        else if (info != null)
        {
            var access = _hostAsPage.Options.Access;
            PaintPrimary(StartAccess(access.ToString()).Resolve(), ActionColour.Host, true, !_hosting, StartSessionNow);
        }
        else
            PaintPrimary(DetailLoading.Resolve(), ActionColour.Host, false, false, null);

        _newSession.SetActive(openHere == null && info != null);
        _newSession.SetEnabled(!_hosting);
        // one hue per action in a row, beside a host primary the sheet button steps back
        if (_primaryHue == ActionColour.Host)
            ActionPaint.Plain(_newSession);
        else
            ActionPaint.Soft(_newSession, ActionColour.Host);
        _save.SetActive(info != null);
        bool saved = WorldDirectory.IsSaved(worldId);
        _save.SetLabel((saved ? SavedLabel : SaveLabel).Resolve());
        if (saved)
            ActionPaint.Solid(_save, ActionColour.Keep);
        else
            ActionPaint.Soft(_save, ActionColour.Keep);
        _manage.SetActive(info is { CanEdit: true });
        _report.SetActive(info != null && !info.OwnerSide && _detailRefusal == null);

        // orbs need a record to point at, a removed world's page has none
        var into = Manager?.FocusedWorld;
        bool spawnable = WorldLink.CanSpawnIn(into, out var spawnReason);
        _orb.SetActive(true);
        _orb.SetEnabled(info != null);
        ShowLinkHint(spawnable ? null : spawnReason);
        var world = into;
        _orbAction = info == null ? null : spawnable
            ? () => ReportLink(WorldOrb.SpawnForPublished(world!, info, out var why), "orb", info.Name, why)
            : () => SetStatus(spawnReason ?? NothingToLink.Resolve(), DashTheme.Warning);
        var target = BestJoinable(live.Sessions);
        _portal.SetActive(target != null);
        if (target != null)
        {
            bool shareable = WorldLink.CanShareSession(target.Entry, out var shareReason);
            string? reason = spawnable ? shareReason : spawnReason;
            var entry = target.Entry;
            _portalAction = spawnable && shareable
                ? () => ReportLink(WorldPortal.Drop(world!, entry, world!.LocalUser, out var why), "portal", entry.Name, why)
                : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
        }
    }

    private string PublishedFacts(PublishedWorldInfo? info)
    {
        if (_detailRefusal != null)
            return _detailRefusal;
        if (info == null)
            return DetailLoading.Resolve();
        var facts = new List<string>(5);
        if (info.Visits > 0)
            facts.Add(Visits(info.Visits).Resolve());
        if (info.Likes > 0)
            facts.Add(LikesFact(info.Likes).Resolve());
        if (info.UpdatedAt > DateTime.MinValue.AddYears(1))
            facts.Add(EditedFact(SessionRow.Ago(DateTime.UtcNow - info.UpdatedAt)).Resolve());
        if (info.Version != null)
            facts.Add(VersionFact(info.Version.Number).Resolve());
        if (info.Version != null && info.Version.TotalBytes > 0)
            facts.Add(Inventory.FormatBytes(info.Version.TotalBytes));
        string line = string.Join(" · ", facts);
        if (info.Moderation == "Hidden" && !string.IsNullOrEmpty(info.HiddenReason))
            return line + "\n" + DetailHiddenBy.WithArgs(info.HiddenReason!).Resolve();
        return line;
    }

    // the big button's own start, the sheet's remembered choices, no sheet in the way
    private void StartSessionNow()
    {
        if (_hosting || _detailWorld is not { } info)
            return;
        var options = _hostAsPage.Options;
        _hosting = true;
        SetStatus(HostingWord.WithArgs(info.Name).Resolve(), DashTheme.TextDim);
        var choices = new WorldHostChoices(null, options.Access, options.MaxUsers, null, options.Mature);
        var listing = options.Listing(null);
        WorldDirectory.SetHostRegion(options.Region);
        StartTask(async () =>
        {
            var opened = await PublishedWorlds.OpenAsync(info.Id, choices: choices);
            await WorldContext.ToWorld();
            _hosting = false;
            if (IsDestroyed)
                return;
            if (opened.World != null)
            {
                WorldDirectory.SetListing(opened.World, listing);
                SetStatus(HostedWord.WithArgs(info.Name).Resolve(), DashTheme.TextDim);
            }
            else
                SetStatus(PublishedWorldWords.Problem(opened.Code, opened.Message), DashTheme.Warning);
            _dataDirty = true;
            MarkDirty();
        });
    }

    private void HostDetailWorldAs()
    {
        if (_detailWorld is not { } info)
            return;
        Enum.TryParse<WorldMode>(info.ModeLock ?? info.Version?.Mode, ignoreCase: true, out var mode);
        OpenHostAs(new WorldHostTarget(info.Name, mode) { WorldId = info.Id, PictureHash = info.ThumbnailHash });
    }

    private void ManageDetailWorld()
    {
        if (_detailWorld is not { } info)
            return;
        ShowPublishPage(info.Name);
        _publishPage.OpenForWorld(info, PublishedWorldDoor.OpenHere(info.Id));
    }

    private void ToggleReport()
    {
        if (_detailWorld is not { } info)
            return;
        if (_reportForm.IsOpen)
            _reportForm.Close();
        else
            _reportForm.Open(info.Id);
    }

    private void ToggleSave()
    {
        if (_detailWorldId.Length == 0)
            return;
        if (_savePanel.IsOpen)
            _savePanel.Close();
        else
            _savePanel.Open(_detailWorldId);
        _detailSizer.Invalidate();
    }

    private void PublishDetailWorld()
    {
        if (_worldsByKey.TryGetValue(_detailKey, out var world) && world != null)
            OpenPublishForWorld(world);
    }

    private bool CanStartOwnAfterFailure()
    {
        var target = JoinFlow.FailedTarget;
        return target?.ListedWorldId is { } id && id.StartsWith("W-", StringComparison.Ordinal);
    }

    private void StartOwnAfterFailure()
    {
        var target = JoinFlow.FailedTarget;
        if (target?.ListedWorldId is not { } id || !id.StartsWith("W-", StringComparison.Ordinal))
            return;
        JoinFlow.Dismiss();
        var info = WorldDirectory.Cached(id);
        OpenHostAs(new WorldHostTarget(info?.Name ?? target.Name, ModeOf(info?.ModeLock ?? info?.Version?.Mode) ?? WorldMode.Social)
            { WorldId = id, PictureHash = info?.ThumbnailHash });
    }

    private List<LiveSession> SessionsOfGroup(string groupKey)
    {
        var found = new List<LiveSession>();
        foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
        {
            if (WorldGroup.KeyOf(session.Entry) == groupKey)
                found.Add(session);
        }
        return found;
    }

    private void SyncLiveDetail()
    {
        HideWorldActions();
        var sessions = SessionsOfGroup(_detailKey);
        if (sessions.Count == 0)
        {
            // a live card whose sessions went may still be a world open here under the same name
            foreach (var open in _openWorlds)
            {
                if (WorldGroup.NormalizeName(WorldDisplayName(open)) != _detailKey)
                    continue;
                _detailKey = KeyForWorld(open);
                _detailKind = DetailKind.Open;
                SyncOpenDetail();
                return;
            }
        }

        var lead = Busiest(sessions);
        string name = lead?.Name ?? (_detailKey.StartsWith("id:", StringComparison.Ordinal) ? UnnamedWorld.Resolve() : _detailKey);
        BrowserParts.SetText(_backName, BrowserParts.Truncate(name, 36));
        var mode = ModeOf(lead?.Mode);
        _heroArt.SetPlaceholder(mode, name);
        _heroArt.SetTexture(lead != null ? OfferThumbnail("live|" + lead.SessionId, lead.ThumbnailBase64, lead.ThumbnailUrl) : null);
        int people = 0, capacity = 0;
        bool mature = false, anyInternet = false;
        var friends = new List<FriendInfo>();
        var hosts = new List<string>();
        foreach (var session in sessions)
        {
            people += session.People;
            capacity += session.Capacity;
            mature |= session.Mature;
            anyInternet |= session.Source == Lumora.Core.Components.Network.SessionSource.Internet;
            friends.AddRange(session.Friends);
            if (session.HostName.Length > 0 && !hosts.Contains(session.HostName))
                hosts.Add(session.HostName);
        }
        ApplyChips(null, mode, (anyInternet ? WorldsLocale.Internet : WorldsLocale.Local).Resolve(), people, capacity, mature);
        SetBy(null, null);
        SetDescription(lead?.Description);
        SetTags(null);
        _detailFriends.Apply(friends, _facesLanded);
        BrowserParts.SetText(_detailFacts, sessions.Count > 0 ? HostedBy(string.Join(", ", hosts)).Resolve() : NoLongerHosted.Resolve());
        BrowserParts.SetActive(_detailPeople.Root, false);
        ApplySessions(sessions);

        LiveSession? here = null;
        foreach (var session in sessions)
        {
            if (session.IsOpenHere)
                here = session;
        }
        if (here != null)
            PaintPrimary(GoThere.Resolve(), ActionColour.Focus, true, true, () => JoinSessionPressed(here));
        else if (BestJoinable(sessions) is { } pick)
            PaintPrimary(JoinWhose(HostName(pick)).Resolve(), ActionColour.Join, true, true, () => JoinSessionPressed(pick));
        else if (lead != null)
        {
            bool waiting = JoinFlow.IsWaitingFor(lead.SessionId);
            PaintPrimary(waiting ? JoinFlow.StageText : WaitWhose(HostName(lead)).Resolve(), ActionColour.Join, false, true, () => JoinSessionPressed(lead));
        }
        else
            PaintPrimary(NobodyHosting.Resolve(), ActionColour.Join, false, false, null);
        SyncLinkActions(BestJoinable(sessions) ?? lead);
    }

    private void SyncOpenDetail()
    {
        _worldsByKey.TryGetValue(_detailKey, out var world);
        if (world == null || world.IsDestroyed)
        {
            GoBack();
            return;
        }
        HideWorldActions();
        // only when the world is yours to save and not the home
        _publish.SetActive(world.IsAuthority && !WorldManager.IsLocalHome(world)
            && (string.IsNullOrEmpty(world.PublishedWorldId) ? !string.IsNullOrEmpty(world.SavedItemId)
                : PublishedWorldLookup.Read(world.PublishedWorldId!)?.World?.CanEdit == true));

        bool focused = ReferenceEquals(world, Manager?.FocusedWorld);
        bool running = world.State == World.WorldState.Running;
        bool loading = !running || world.IsSessionStartPending;
        string name = WorldDisplayName(world);
        BrowserParts.SetText(_backName, BrowserParts.Truncate(name, 36));
        _heroArt.SetPlaceholder(world.Mode, name);
        _heroArt.SetTexture(OfferThumbnail(_detailKey, world.PreviewThumbnailBase64));
        var access = world.RootSlot?.GetComponent<WorldSettings>()?.AccessLevel.Value;
        ApplyChips(null, world.Mode, (world.IsAuthority ? HostingWordShort : GuestWord).Resolve(), 0, 0, IsMature(world));
        SetBy(null, null);
        SetDescription(world.Session?.Metadata?.Description);
        SetTags(null);
        _detailFriends.Apply(FriendsInWorld(world), _facesLanded);
        BrowserParts.SetActive(_detailPeople.Root, true);
        _detailPeople.Apply(world);

        var facts = new List<string>(4);
        var host = world.Session?.Metadata?.HostUsername;
        if (!string.IsNullOrWhiteSpace(host))
            facts.Add(HostedBy(host).Resolve());
        if (!running || world.IsLoading)
            facts.Add(world.LoadStateDescription.Resolve());
        if (access.HasValue)
            facts.Add(AccessLabels.Label(access.Value).Resolve());
        facts.Add(UsersWord(world.GetAllUsers().Count).Resolve());
        if (focused)
            facts.Add(YouAreHere.Resolve());
        BrowserParts.SetText(_detailFacts, facts.Count == 0 ? OpenFact.Resolve() : string.Join(" · ", facts));

        BrowserParts.SetActive(_sessionsHeader, false);
        _sessions.SetActive(false);

        var captured = world;
        PaintPrimary((focused ? YouAreHere : loading ? LoadingWord : GoThere).Resolve(), ActionColour.Focus, true, !focused && !loading,
            () => FocusWorld(captured));
        // closing the focused world needs somewhere to go so the button only shows when a fallback exists
        var close = CloseActionFor(world);
        _close.SetActive(close != null);
        _closeAction = close;
        SyncLinkActionsForWorld(captured);
    }

    private IReadOnlyList<FriendInfo> FriendsInWorld(World world)
    {
        string? id = world.SessionID?.Value;
        foreach (var session in WorldDirectory.FriendSessions())
        {
            if (string.Equals(session.SessionId, id, StringComparison.OrdinalIgnoreCase))
                return session.Friends;
        }
        return Array.Empty<FriendInfo>();
    }

    private void SyncLinkActions(LiveSession? target)
    {
        var into = Manager?.FocusedWorld;
        bool spawnable = WorldLink.CanSpawnIn(into, out var spawnReason);
        bool shareable = WorldLink.CanShareSession(target?.Entry, out var shareReason);
        bool ready = target != null && spawnable && shareable;
        string? reason = spawnable ? shareReason : spawnReason;
        var entry = target?.Entry;
        var world = into;
        _orb.SetActive(true);
        _portal.SetActive(true);
        _orb.SetEnabled(target != null);
        _portal.SetEnabled(target != null);
        ShowLinkHint(ready ? null : reason);
        // stays pressable when refused so the press shows the reason
        _orbAction = ready
            ? () => ReportLink(WorldOrb.SpawnForSession(world!, entry!, out var why), "orb", entry!.Name, why)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
        _portalAction = ready
            ? () => ReportLink(WorldPortal.Drop(world!, entry!, world!.LocalUser, out var why), "portal", entry!.Name, why)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
    }

    private void SyncLinkActionsForWorld(World target)
    {
        var into = Manager?.FocusedWorld;
        bool spawnable = WorldLink.CanSpawnIn(into, out var spawnReason);
        bool shareable = WorldLink.CanShareSession(target, out var shareReason);
        bool ready = spawnable && shareable;
        string? reason = spawnable ? shareReason : spawnReason;
        var world = into;
        _orb.SetActive(true);
        _portal.SetActive(true);
        _orb.SetEnabled(true);
        _portal.SetEnabled(true);
        ShowLinkHint(ready ? null : reason);
        _orbAction = ready
            ? () => ReportLink(WorldOrb.SpawnForWorld(world!, target, out var why), "orb", WorldDisplayName(target), why)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
        _portalAction = ready
            ? () => ReportLink(WorldPortal.DropForWorld(world!, target, world!.LocalUser, out var why), "portal", WorldDisplayName(target), why)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
    }

    private void ShowLinkHint(string? reason)
    {
        bool show = !string.IsNullOrEmpty(reason);
        BrowserParts.SetActive(_linkHintRow, show);
        BrowserParts.SetText(_linkHint, show ? LinkHint(reason!).Resolve() : string.Empty);
    }

    // what is the locale select word, orb or portal
    private void ReportLink(bool spawned, string what, string? name, string? reason)
    {
        var label = string.IsNullOrEmpty(name) ? ThatWorld : LocaleText.Plain(name);
        if (spawned)
            SetStatus(LinkPlaced(what, label).Resolve(), DashTheme.TextDim);
        else
            SetStatus(LinkFailed(what, reason != null ? LocaleText.Plain(reason) : LinkRefused).Resolve(), DashTheme.Warning);
    }
}
