// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickWorldPage
{
    private const int PeopleMost = 64;

    private static readonly LocaleText RefreshLabel = "Worlds.Refresh".AsLocale("Refresh");
    private static readonly LocaleText OrbLabel = "Worlds.Detail.GetOrb".AsLocale("Get orb");
    private static readonly LocaleText PortalLabel = "Worlds.Orb.Menu.Portal".AsLocale("Open a portal");
    private static readonly LocaleText ManageLabel = "Worlds.Published.Manage".AsLocale("Manage");
    private static readonly LocaleText PublishLabel = "Worlds.Published.Publish".AsLocale("Publish");
    private static readonly LocaleText CloseLabel = "Worlds.Close.Button".AsLocale("Close");
    private static readonly LocaleText OptionsLabel = "Worlds.Detail.Options".AsLocale("More options");
    private static readonly LocaleText OptionsTip = "Worlds.Detail.Options.Tip".AsLocale("Name, mode, language, region and how many fit");
    private static readonly LocaleText LoadingLabel = "Worlds.Open.Loading".AsLocale("Loading");
    private static readonly LocaleText FeaturedLabel = "Worlds.Published.Badge.Featured".AsLocale("Featured");
    private static readonly LocaleText FoundFar = "Worlds.Detail.Internet".AsLocale("found on the internet");
    private static readonly LocaleText FoundNear = "Worlds.Detail.Network".AsLocale("found on your network");
    private static LocaleText SessionsHead(int count) => "Worlds.Detail.SessionsCount".AsLocale("Sessions, {0}", count);
    private static LocaleText PeopleHead(int count) => "Worlds.Detail.People".AsLocale("People here, {0}", count);
    private static LocaleText Changed(string ago) => "Worlds.Detail.Updated".AsLocale("last change {0}", ago);
    private static LocaleText VisitsFact(long visits) => "Worlds.Card.Visits".AsLocale("{0, plural, one {# visit} other {# visits}}", visits);
    private static LocaleText LikesFact(long likes) => "Worlds.Detail.Likes".AsLocale("{0, plural, one {# like} other {# likes}}", likes);
    private static LocaleText EditedFact(string ago) => "Worlds.Detail.Edited".AsLocale("updated {0}", ago);
    private static LocaleText VersionFact(int number) => "Worlds.Published.Detail.Version".AsLocale("version {0}", number);
    private static LocaleText HiddenBy(string why) => "Worlds.Published.Detail.Hidden".AsLocale("Hidden by staff: {0}", why);
    private static LocaleText ModeWord(string mode) => "Worlds.Detail.ModeWord".AsLocale("{0} mode", mode);
    private static LocaleText LinkHint(string reason) => "Worlds.Link.Hint".AsLocale("Orb and portal: {0}", reason);
    private static LocaleText PersonLine(string role, string device, string capture, string away)
        => "Worlds.Detail.People.Status".AsLocale(
            "{0, select, youhost {You, host} you {You} host {Host} other {Guest}}, {1, select, vr {VR} other {Desktop}}{2, select, live {, live} recording {, recording} other {}}{3, select, away {, away} other {}}",
            role, device, capture, away);

    private ProfileLink? _byLink;
    private Text? _traits;
    private Text? _factsLine;
    private readonly List<(string Tag, PickChip Chip)> _tagChips = new();
    private Slot? _sessionCard;
    private Text? _sessionHead;
    private Text? _sessionNote;
    private readonly List<WorldSessionLine> _sessionLines = new();
    private readonly List<string> _sessionOrder = new();
    private int _sessionsShown;
    private int _seenRevision = -1;
    private DateTime _revisionAt = DateTime.UtcNow;
    private Slot? _peopleCard;
    private Text? _peopleHead;
    private Slot? _peopleHost;
    private readonly List<SocialCard> _peopleCards = new();
    private readonly List<User> _users = new();
    private readonly GroupFaces _peopleFaces = new();
    private int _peopleShown;
    private int _peopleAcross = 2;
    private float _sessionWidth;
    private BigAction? _options;
    private Slot? _doHost;
    private readonly List<BigAction> _does = new();
    private BigAction? _keep;
    private BigAction? _orb;
    private BigAction? _portal;
    private BigAction? _manage;
    private BigAction? _publish;
    private BigAction? _copyUrl;
    private BigAction? _close;
    private BigAction? _tell;
    private Slot? _keepHost;
    // a panel that just opened is scrolled into view once its laid out
    private DateTime _openedAt;
    private (float Top, float Bottom)? _revealed;
    private SaveToListPanel? _keepPanel;
    private Action? _orbPress;
    private Action? _portalPress;
    private Text? _linkHint;

    private WorldsScreen? Worlds => Frame as WorldsScreen;

    // true while the big button shows a join pressed here, the join strip hides then
    internal bool Speaks => _joinedAt != DateTime.MaxValue && Lumora.Core.Components.UI.Worlds.JoinFlow.Stage != JoinStage.Idle;

    internal IReadOnlyList<WorldSessionLine> SessionLines => _sessionLines.GetRange(0, _sessionsShown);
    internal int PeopleCards => _peopleCard?.ActiveSelf.Value == true ? _peopleShown : 0;
    internal SaveToListPanel? KeepPanel => _keepPanel;
    internal string FactsLineShown => _factsLine?.Content.Value ?? string.Empty;
    internal string TraitsShown => _traits?.Content.Value ?? string.Empty;
    internal BigAction? OptionsButton => _options;
    internal string HintShown => _linkHint is { } hint && hint.Slot.ActiveSelf.Value ? hint.Content.Value : string.Empty;
    internal IReadOnlyList<(string Tag, PickChip Chip)> TagChips => _tagChips;
    internal BigAction? DoButton(string what) => what switch
    {
        "save" => _keep,
        "orb" => _orb,
        "portal" => _portal,
        "manage" => _manage,
        "publish" => _publish,
        "copyurl" => _copyUrl,
        "close" => _close,
        "report" => _tell,
        _ => null,
    };

    private void BuildRich(Dashboard dash, Slot body)
    {
        _by!.HitTarget.Value = true;
        _byLink = ProfileLink.On(_by);
        _traits = Words(body, "Traits", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim);
        _factsLine = Wrapped(Words(body, "FactsLine", Regular(dash), 12.5f, DashTheme.TextMuted));
        _head!.AddTool("refresh", RefreshLabel, ActionColour.Of(ActionColour.Worlds), ReadAgain);

        _sessionCard = Card(body, "Sessions");
        _sessionHead = CardHead(_sessionCard, dash, TextHorizontalAlignment.Left);
        _sessionNote = CardHead(_sessionCard, dash, TextHorizontalAlignment.Right);
        ListingStyle.SetTextColor(_sessionNote, DashTheme.TextMuted);
        _peopleCard = Card(body, "PeopleHere");
        _peopleHead = CardHead(_peopleCard, dash, TextHorizontalAlignment.Left);
        _peopleHost = SettingsUI.Fill(_peopleCard, "People", CardPad, 0f, CardPad, 0f);

        _options = new BigAction(dash, Part(_own!, "Options"), "settings", OptionsLabel, DashTheme.TextDim, BigAction.Look.Plain, PressOptions, centred: true);

        _doHost = Part(body, "Does");
        _keep = Do(dash, "Save", "save", QuickWorldLocale.Save, ActionColour.Of(ActionColour.Keep), PressKeep);
        _orb = Do(dash, "Orb", "compass", OrbLabel, ActionColour.Of(ActionColour.Worlds), () => _orbPress?.Invoke());
        _portal = Do(dash, "Portal", "leave", PortalLabel, ActionColour.Of(ActionColour.Portal), () => _portalPress?.Invoke());
        _manage = Do(dash, "Manage", "settings", ManageLabel, ActionColour.Of(ActionColour.Publish), () => Worlds?.Manage(_entry!));
        _publish = Do(dash, "Publish", "broadcast", PublishLabel, ActionColour.Of(ActionColour.Publish), PressPublish);
        _copyUrl = Do(dash, "CopyUrl", "copy", ServerWorldUrl.Label, ActionColour.Of(ActionColour.CopyWorldUrl), PressCopyUrl);
        _close = Do(dash, "Close", "close", CloseLabel, ActionColour.Destroy, PressClose, BigAction.Look.Danger);
        _tell = Do(dash, "Report", "alert", WorldReportForm.Report, ActionColour.Of(ActionColour.Report), PressReport);
        _linkHint = Wrapped(Words(body, "LinkHint", Regular(dash), 12.5f, DashTheme.Warning));
        _linkHint.Slot.ActiveSelf.Value = false;

        _keepHost = Part(body, "KeepHost");
        _keepHost.ActiveSelf.Value = false;
    }

    private static Slot Card(Slot body, string name)
    {
        var slot = Part(body, name);
        slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        slot.ActiveSelf.Value = false;
        return slot;
    }

    private static Text CardHead(Slot card, Dashboard dash, TextHorizontalAlignment align)
    {
        var text = SettingsUI.Label(card, "Head", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, align,
            new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad, -(10f + 18f)), new float2(-CardPad, -10f)).Shrinks();
        text.HitTarget.Value = false;
        return text;
    }

    private BigAction Do(Dashboard dash, string name, string icon, in LocaleText word, in color hue, Action press, BigAction.Look look = BigAction.Look.Plain)
    {
        var action = new BigAction(dash, Part(_doHost!, name), icon, word, hue, look, press);
        _does.Add(action);
        return action;
    }

    private void ReadAgain()
    {
        _sessionOrder.Clear();
        WorldDirectory.Refresh();
        if (_entry is { Published: true, WorldId: { } id })
            _ = WorldDirectory.GetWorldAsync(id, fresh: true);
        Poll();
    }

    private void PressOptions()
    {
        if (_entry is not { } entry)
            return;
        var mode = entry.Mode ?? WorldMode.Builder;
        Worlds?.OpenHostAs(entry.IsSave
            ? new WorldHostTarget(entry.Name, mode) { ItemId = entry.ItemId, ItemOwner = InventorySync.Account, ItemFolder = entry.ItemFolder, PictureHash = entry.PictureHash }
            : new WorldHostTarget(entry.Name, mode) { WorldId = entry.WorldId, PictureHash = entry.PictureHash });
    }

    private void PressPublish()
    {
        if (_entry?.Open is { } world)
            Worlds?.OpenPublishForWorld(world);
        else if (_entry is { IsSave: true } save)
            Worlds?.OpenPublishForItem(save.ItemId!, save.Name, save.PictureHash);
    }

    private void PressClose()
    {
        if (_entry?.Open is { } world)
            Worlds?.CloseWorld(world);
    }

    private void PressKeep()
    {
        if (_entry is not { Published: true, WorldId: { } worldId } || Dash is not { } dash)
            return;
        if (_keepPanel is { IsOpen: true })
            _keepPanel.Close();
        else
        {
            _keepPanel ??= new SaveToListPanel(this, dash, _keepHost!, () => _relay = true);
            _keepPanel.Open(worldId);
            _openedAt = DateTime.UtcNow;
        }
        _relay = true;
        Poll();
    }

    private static LiveSession? BestFor(QuickWorldEntry entry)
    {
        LiveSession? best = null;
        foreach (var session in entry.Sessions)
        {
            if (!session.HasSpace || session.IsOpenHere || WorldDirectory.CanJoin(session) != JoinBlock.None)
                continue;
            if (best == null || session.Friends.Count > best.Friends.Count || session.Friends.Count == best.Friends.Count && session.People > best.People)
                best = session;
        }
        return best;
    }

    private void PollRich(QuickWorldFeed feed, QuickWorldEntry entry)
    {
        var world = entry.Open;
        if (world is { IsDestroyed: true })
        {
            GoBack?.Invoke();
            return;
        }
        int revision = WorldDirectory.Revision;
        if (revision != _seenRevision)
        {
            _seenRevision = revision;
            _revisionAt = DateTime.UtcNow;
        }
        if (world != null && _peopleFaces.Tick())
            _relay = true;
        _head!.Set(world != null ? WorldManager.DisplayName(world) : entry.Name, string.Empty, back: true);
        ListingStyle.SetText(_by!, world != null ? HostLine(world) : entry.IsSave ? QuickWorldLocale.YourSave.Resolve() : QuickWorldWords.CreatorLine(entry));
        _byLink!.Bind(entry.Record is { OwnerIsGroup: false } owned ? owned.OwnerId : null, DashTheme.Text);
        ListingStyle.SetText(_people!, QuickWorldWords.People(entry.People));
        Show(_people!.Slot, !entry.IsSave);
        Show(_peopleGlyph!.Slot, !entry.IsSave);
        Tell(_warnings!, Warn(entry));
        Tell(_traits!, Traits(entry));
        if (world != null)
            DescribeOpen(world);
        else
            Describe(entry);
        Tell(_factsLine!, FactsOf(entry));
        ShowTagChips(entry.Record?.Tags);
        Show(_mature!, entry.Mature);
        ShowPicture(feed, entry);

        _access!.Refresh();
        if (world != null)
            ShowGoTo(world);
        else
            ShowGo(entry, feed.SignedIn);
        ShowSessions(world == null ? entry.Sessions : Array.Empty<LiveSession>());
        ShowPeopleHere(world);
        ShowOwn(entry, feed.SignedIn);
        Show(_places!, false);
        Show(_actions!, false);
        ShowDoes(entry, feed.SignedIn);

        bool reporting = _form is { IsOpen: true };
        if (reporting)
            Follow(_form!.Root, ref _formTall);
        Show(_formHost!, reporting);
        _keepPanel?.Sync();
        Show(_keepHost!, _keepPanel is { IsOpen: true });
        Show(_status!.Slot, false);
        if (_relay && _laidFor.x > 1f)
            Lay(_laidFor.x, _laidFor.y);
        if (_revealed is not { } part)
            return;
        _revealed = null;
        Reveal(part.Top, part.Bottom);
    }

    private void Reveal(float top, float bottom)
    {
        var scroll = _pane!.Scroll;
        float room = SettingsUI.Rect(_pane.Slot).ArrangedRect.height;
        float at = scroll.AbsolutePosition.y;
        float to = bottom > at + room ? MathF.Min(top, bottom - room) : MathF.Min(at, top);
        if (room > 1f && MathF.Abs(to - at) > 0.5f)
            scroll.AbsolutePosition = new float2(0f, MathF.Min(to, MathF.Max(0f, _pane.ContentHeight - room)));
    }

    // the form only knows its height after a layout because its choices wrap
    private void Follow(Slot form, ref float held)
    {
        if (SettingsUI.Rect(form).ArrangedRect.height is > 100f and var tall && MathF.Abs(tall - held) > 0.5f)
        {
            held = tall;
            _relay = true;
        }
    }

    private void Tell(Text text, string words)
    {
        if (text.Content.Value != words)
        {
            text.Content.Value = words;
            _relay = true;
        }
        Show(text.Slot, words.Length > 0);
    }

    private static string HostLine(World world)
        => world.Session?.Metadata?.HostUsername is { Length: > 0 } host ? QuickWorldLocale.HostedBy(host).Resolve() : string.Empty;

    private static string Warn(QuickWorldEntry entry)
    {
        var words = new List<string>();
        foreach (var label in entry.Labels)
            words.Add(WorldBrowsingWords.Label(label));
        if (entry.Platform == WorldPlatforms.PcOnly)
            words.Add(WorldBrowsingWords.Platform(entry.Platform));
        return string.Join(", ", words);
    }

    private static string Traits(QuickWorldEntry entry)
    {
        var words = new List<string>(4);
        if (entry.Mode is { } mode)
            words.Add(ModeWord(WorldsLocale.Mode(mode).Resolve()).Resolve());
        if (entry.Open is { } world)
        {
            if (world.State != World.WorldState.Running || world.IsLoading)
                words.Add(world.LoadStateDescription.Resolve());
            if (world.RootSlot?.GetComponent<WorldSettings>()?.AccessLevel.Value is { } access)
                words.Add(AccessLabels.Label(access).Resolve());
        }
        if (entry.Platform == WorldPlatforms.Standalone)
            words.Add(WorldBrowsingWords.Platform(entry.Platform));
        if (entry.Record?.Featured == true)
            words.Add(FeaturedLabel.Resolve());
        if (entry.Open == null && !entry.Published && entry.Sessions.Count > 0)
        {
            bool far = false;
            foreach (var session in entry.Sessions)
                far |= session.Source == Network.SessionSource.Internet;
            words.Add((far ? FoundFar : FoundNear).Resolve());
        }
        return string.Join(", ", words);
    }

    private void DescribeOpen(World world)
    {
        string words = world.Session?.Metadata?.Description ?? string.Empty;
        if (_description!.Content.Value != words)
        {
            _description.Content.Value = words;
            _relay = true;
        }
        ListingStyle.SetTextColor(_description, DashTheme.Text);
    }

    private static string FactsOf(QuickWorldEntry entry)
    {
        if (entry.Record is not { } record)
            return string.Empty;
        var facts = new List<string>(6);
        if (record.Visits > 0)
            facts.Add(VisitsFact(record.Visits).Resolve());
        if (record.Likes > 0)
            facts.Add(LikesFact(record.Likes).Resolve());
        if (record.UpdatedAt > DateTime.MinValue.AddYears(1))
            facts.Add(EditedFact(WorldAgo.Since(record.UpdatedAt)).Resolve());
        if (record.Version is { } version)
        {
            facts.Add(VersionFact(version.Number).Resolve());
            if (version.TotalBytes > 0)
                facts.Add(Inventory.FormatBytes(version.TotalBytes));
        }
        string line = string.Join(", ", facts);
        return record.Moderation == "Hidden" && !string.IsNullOrEmpty(record.HiddenReason) ? line + "\n" + HiddenBy(record.HiddenReason!).Resolve() : line;
    }

    private void ShowTagChips(IReadOnlyList<string>? tags)
    {
        int count = tags?.Count ?? 0;
        bool same = count == _tagChips.Count;
        for (int i = 0; same && i < count; i++)
            same = _tagChips[i].Tag == tags![i];
        if (same)
            return;
        foreach (var (_, chip) in _tagChips)
            chip.Slot.Destroy();
        _tagChips.Clear();
        for (int i = 0; i < count; i++)
        {
            string tag = tags![i];
            _tagChips.Add((tag, new PickChip(Dash!, _pane!.Content, "TagChip" + i, "#" + WorldTagWords.Label(tag), ActionColour.Of(ActionColour.Worlds),
                () => SearchFor?.Invoke(tag))));
        }
        _relay = true;
    }

    private void ShowGoTo(World world)
    {
        bool focused = ReferenceEquals(world, Engine.Current?.WorldManager?.FocusedWorld);
        bool loading = world.State != World.WorldState.Running || world.IsSessionStartPending;
        _go!.Set(QuickWorldLocale.GoThere.Resolve(), (focused ? QuickWorldLocale.HereAlready : loading ? LoadingLabel : QuickWorldLocale.OpenBehind).Resolve(), !focused && !loading);
    }

    // only sorted again when a session comes or goes, so rows dont jump while the counts change
    private void ShowSessions(IReadOnlyList<LiveSession> sessions)
    {
        bool known = sessions.Count == _sessionOrder.Count;
        foreach (var session in sessions)
            known = known && _sessionOrder.Contains(session.SessionId);
        if (!known)
        {
            var sorted = new List<LiveSession>(sessions);
            sorted.Sort(WorldSessionLine.Rank);
            _sessionOrder.Clear();
            foreach (var session in sorted)
                _sessionOrder.Add(session.SessionId);
            _relay = true;
        }
        Show(_sessionCard!, sessions.Count > 0);
        _sessionsShown = 0;
        if (sessions.Count > 0)
        {
            ListingStyle.SetText(_sessionHead!, SessionsHead(sessions.Count).Resolve());
            ListingStyle.SetText(_sessionNote!, Changed(WorldAgo.Since(_revisionAt)).Resolve());
            var friends = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var friend in Engine.Current?.Social?.Friends ?? (IReadOnlyList<FriendInfo>)Array.Empty<FriendInfo>())
                friends.Add(friend.Username);
            foreach (var id in _sessionOrder)
            {
                LiveSession? session = null;
                foreach (var candidate in sessions)
                {
                    if (candidate.SessionId == id)
                        session = candidate;
                }
                if (session != null)
                    ShowSession(session, friends);
            }
        }
        for (int i = _sessionsShown; i < _sessionLines.Count; i++)
            Show(_sessionLines[i].Slot, false);
    }

    private void ShowSession(LiveSession session, HashSet<string> friends)
    {
        if (_sessionsShown == _sessionLines.Count)
        {
            _sessionLines.Add(new WorldSessionLine(Dash!, SettingsUI.Child(_sessionCard!, "Session" + _sessionsShown, new float2(0f, 1f), new float2(1f, 1f),
                float2.Zero, float2.Zero), PressSession));
            _relay = true;
        }
        var line = _sessionLines[_sessionsShown];
        Show(line.Slot, true);
        var current = Lumora.Core.Components.UI.Worlds.JoinFlow.Current;
        var urls = session.Entry.AllJoinUrls;
        bool joining = current != null && urls.Count > 0 && current.Address == urls[0];
        float tall = line.Height;
        line.Bind(session, WorldDirectory.CanJoin(session), Lumora.Core.Components.UI.Worlds.JoinFlow.IsWaitingFor(session.SessionId), joining, Going, Names(session, friends),
            _sessionsShown == 0, _sessionWidth);
        _relay |= line.Height != tall;
        _sessionsShown++;
    }

    private void PressSession(LiveSession session)
    {
        if (Lumora.Core.Components.UI.Worlds.JoinFlow.IsWaitingFor(session.SessionId))
            PressCancel();
        else
            Join(session);
    }

    // a friend only named by the hosts user list hasnt shared where they are, so that name stays out - xlinka
    private static List<string> Names(LiveSession session, HashSet<string> friends)
    {
        var names = new List<string>();
        foreach (var friend in session.Friends)
            names.Add(friend.Username);
        foreach (var name in session.Entry.UserList)
        {
            if (!friends.Contains(name) && !string.Equals(name, session.HostName, StringComparison.OrdinalIgnoreCase))
                names.Add(name);
        }
        return names;
    }

    private void ShowPeopleHere(World? world)
    {
        Show(_peopleCard!, world != null);
        if (world == null)
            return;
        _users.Clear();
        world.GetAllUsers(_users);
        _users.RemoveAll(static u => u == null || u.IsDestroyed);
        ListingStyle.SetText(_peopleHead!, PeopleHead(_users.Count).Resolve());
        var social = Engine.Current?.Social;
        var entries = new List<SocialEntry>(_users.Count);
        foreach (var user in _users)
        {
            if (entries.Count >= PeopleMost)
                break;
            string? account = user.IsGuest ? null : user.AccountId?.Value;
            bool known = !string.IsNullOrEmpty(account);
            var look = known ? _peopleFaces.Of(account!, null, null) : default;
            var friend = known ? social?.FindFriend(account!) : null;
            entries.Add(new SocialEntry
            {
                Key = user.ReferenceID.ToString(),
                AccountId = known ? account : null,
                Name = SessionPermissionsPanel.DisplayName(user),
                NameInk = friend != null ? PeopleFormat.NameColor(friend.NameColor) : DashTheme.Text,
                Hash = look.Hash,
                Moving = look.Animated,
                Line = LineOf(world, user),
            });
        }
        _users.Clear();
        if (entries.Count != _peopleShown)
        {
            _peopleShown = entries.Count;
            _relay = true;
        }
        for (int from = 0; from < System.Math.Max(entries.Count, _peopleCards.Count); from += _peopleAcross)
        {
            SocialCardsTemplate.Fill(_peopleCards, entries, from, _peopleAcross, MakePerson,
                10f + PlaceHead + from / _peopleAcross * (SocialCard.Mini.Height + SocialCardsTemplate.Gap), SocialCard.Mini.Height);
        }
    }

    private SocialCard MakePerson(int index)
        => new(Dash!, SettingsUI.Child(_peopleHost!, "Person" + index, float2.Zero, float2.One, float2.Zero, float2.Zero), SocialCard.Mini, (person, _) =>
        {
            if (!string.IsNullOrEmpty(person.AccountId))
                Frame?.OpenPerson(person.AccountId);
        });

    private static string LineOf(World world, User user)
    {
        var permissions = world.DataModelPermissions;
        bool host = permissions != null && ReferenceEquals(permissions.GetRole(user), permissions.HostRole);
        string role = ReferenceEquals(user, world.LocalUser) ? host ? "youhost" : "you" : host ? "host" : "guest";
        string capture = user.IsLive.Value || user.Capture.Value == Photos.CaptureState.Streaming ? "live"
            : user.Capture.Value == Photos.CaptureState.Recording ? "recording" : "none";
        return PersonLine(role, user.VRActive.Value ? "vr" : "desktop", capture, user.PresentInWorld.Value ? "here" : "away").Resolve();
    }

    private void ShowDoes(QuickWorldEntry entry, bool signedIn)
    {
        var info = entry.Record;
        bool saved = entry.Published && WorldDirectory.IsSaved(entry.WorldId!);
        Show(_keep!.Slot, entry.Published);
        _keep.Set(saved ? QuickWorldLocale.Saved : QuickWorldLocale.Save, saved ? "check" : "save");
        _keep.SetAvailable(signedIn, (signedIn ? QuickWorldLocale.SaveTip : QuickWorldLocale.SaveSignedOut).Resolve());
        Show(_manage!.Slot, info is { CanEdit: true });
        Show(_publish!.Slot, entry.IsSave || entry.Open is { } open && Worlds?.CanPublish(open) == true);
        Show(_copyUrl!.Slot, UrlOf(entry) != null);
        Show(_close!.Slot, entry.Open is { } shut && Worlds?.CanClose(shut) == true);
        Show(_tell!.Slot, info != null && !info.OwnerSide && WorldDirectory.RefusalOf(entry.WorldId!) == null);
        bool links = !entry.IsSave;
        var target = entry.Open == null ? BestFor(entry) : null;
        if (target == null && !entry.Published && entry.Sessions.Count > 0)
            target = entry.Sessions[0];
        Show(_orb!.Slot, links);
        Show(_portal!.Slot, links && (entry.Open != null || target != null));
        string why = links ? Link(entry, target) ?? string.Empty : string.Empty;
        Tell(_linkHint!, why.Length == 0 ? string.Empty : LinkHint(why).Resolve());
        _options!.SetAvailable(!Going, OptionsTip.Resolve());
    }

    // returns the reason, both buttons stay pressable when refused so the press can say it again
    private string? Link(QuickWorldEntry entry, LiveSession? target)
    {
        var into = Engine.Current?.WorldManager?.FocusedWorld;
        bool spawns = WorldLink.CanSpawnIn(into, out var why);
        string? shut = null;
        bool shares = entry.Open != null ? WorldLink.CanShareSession(entry.Open, out shut) : target != null && WorldLink.CanShareSession(target.Entry, out shut);
        bool ready = spawns && shares;
        string? reason = spawns ? shut : why;
        void Say(bool placed, string what, string name, string? no) => Worlds?.SayLinked(placed, what, name, no);

        if (entry.Open is { } world)
        {
            string name = WorldManager.DisplayName(world);
            _orbPress = ready ? () => Say(WorldOrb.SpawnForWorld(into!, world, out var no), "orb", name, no) : () => Say(false, "orb", name, reason);
            _portalPress = ready ? () => Say(WorldPortal.DropForWorld(into!, world, into!.LocalUser, out var no), "portal", name, no) : () => Say(false, "portal", name, reason);
            return ready ? null : reason;
        }
        var session = target?.Entry;
        _portalPress = ready ? () => Say(WorldPortal.Drop(into!, session!, into!.LocalUser, out var no), "portal", session!.Name, no)
            : () => Say(false, "portal", entry.Name, reason);
        // the orb of a published world works with no session running
        if (entry.Record is { } record)
        {
            _orb!.SetAvailable(true);
            _orbPress = spawns ? () => Say(WorldOrb.SpawnForPublished(into!, record, out var no), "orb", record.Name, no) : () => Say(false, "orb", record.Name, why);
            return spawns ? null : why;
        }
        _orb!.SetAvailable(session != null);
        _orbPress = ready ? () => Say(WorldOrb.SpawnForSession(into!, session!, out var no), "orb", session!.Name, no) : () => Say(false, "orb", entry.Name, reason);
        return ready ? null : reason;
    }

    private float LayRich(float width, float tall)
    {
        bool stacked = width < StackUnder;
        float left = stacked ? width : MathF.Round((width - ColumnGap) * 0.44f);
        float right = stacked ? width : width - ColumnGap - left;
        float x = stacked ? 0f : left + ColumnGap;

        float picture = MathF.Round(stacked ? MathF.Min(left * 9f / 16f, tall * 0.5f) : left * 9f / 16f);
        SettingsUI.Place(_art!, 0f, 0f, left, picture);
        float y = picture + 12f;
        if (stacked)
            y = Place(_go!.Slot, 0f, y, width, BigGoButton.Height);
        void Line(Text text, float height, float after)
        {
            if (!text.Slot.ActiveSelf.Value || text.Content.Value.Length == 0)
                return;
            SettingsUI.Place(text.Slot, 2f, y, left - 2f, height);
            y += height + after;
        }
        if (_by!.Content.Value.Length > 0)
        {
            // only as wide as the words so the empty rest of the line doesnt open the profile
            SettingsUI.Place(_by.Slot, 2f, y, MathF.Min(left - 2f, BigAction.Letters(_by.Content.Value) * 1.2f + 8f), LineHeight);
            y += LineHeight + 4f;
        }
        if (_people!.Slot.ActiveSelf.Value)
        {
            SettingsUI.Place(_peopleGlyph!.Slot, 2f, y + 3f, 13f, 13f);
            SettingsUI.Place(_people.Slot, 21f, y, left - 21f, 19f);
            y += 19f + 5f;
        }
        Line(_traits!, 18f, 5f);
        Line(_warnings!, 18f, 5f);
        y += 4f;
        float said = _description!.Content.Value.Length > 0 ? DescriptionHeight(left) : 0f;
        SettingsUI.Place(_description.Slot, 2f, y, left - 2f, MathF.Max(1f, said));
        y += said + (said > 0f ? 8f : 0f);
        if (_factsLine!.Slot.ActiveSelf.Value)
        {
            float lines = 0f;
            foreach (var part in _factsLine.Content.Value.Split('\n'))
                lines += BigAction.LinesFor(part, 12.5f, left - 4f);
            float high = lines * 16.5f + 2f;
            SettingsUI.Place(_factsLine.Slot, 2f, y, left - 2f, high);
            y += high + 8f;
        }
        if (_tagChips.Count > 0)
            y += PickChip.Flow(TagsOnly(), 0f, y, left) + 8f;
        if (!stacked)
            y = LayFollowUps(0f, y + 4f, left);
        float leftEnd = y;

        y = stacked ? leftEnd + Gap : 0f;
        if (!stacked)
            y = Place(_go!.Slot, x, y, right, BigGoButton.Height);
        if (_sessionWidth != right - CardPad * 2f)
        {
            _sessionWidth = right - CardPad * 2f;
            if (_entry is { Open: null } shown)
                ShowSessions(shown.Sessions);
        }
        if (_sessionCard!.ActiveSelf.Value)
            y = Place(_sessionCard, x, y, right, LaySessions());
        int across = right < 380f ? 1 : 2;
        if (across != _peopleAcross)
        {
            _peopleAcross = across;
            ShowPeopleHere(_entry?.Open);
            _relay = false;
        }
        if (_peopleCard!.ActiveSelf.Value)
        {
            int rows = (_peopleShown + across - 1) / across;
            y = Place(_peopleCard, x, y, right, 10f + PlaceHead + rows * (SocialCard.Mini.Height + SocialCardsTemplate.Gap) + 6f);
        }
        if (_own!.ActiveSelf.Value)
            y = Place(_own, x, y, right, LayOwnRich(right));
        if (stacked)
            y = LayFollowUps(x, y, right);
        return MathF.Max(leftEnd, y - Gap) + Foot;
    }

    private float LaySessions()
    {
        float y = 10f + PlaceHead;
        for (int i = 0; i < _sessionsShown; i++)
        {
            float tall = _sessionLines[i].Height;
            SettingsUI.SetOffsets(SettingsUI.Rect(_sessionLines[i].Slot), new float2(CardPad, -(y + tall)), new float2(-CardPad, -y));
            y += tall;
        }
        return y + 4f;
    }

    private float LayFollowUps(float x, float y, float width)
    {
        y = LayDoes(x, y, width);
        if (_linkHint!.Slot.ActiveSelf.Value)
            y = Place(_linkHint.Slot, x + 2f, y - 2f, width - 4f, BigAction.LinesFor(_linkHint.Content.Value, 12.5f, width - 4f) * 16.5f + 2f);
        float from = y;
        if (_keepHost!.ActiveSelf.Value)
            y = Place(_keepHost, x, y, width, _keepPanel!.Layout(width));
        if (_formHost!.ActiveSelf.Value)
            y = Place(_formHost, x, y, width, _formTall);
        // a form takes a moment to know its height, so keep it in view for the first second
        if (y > from && DateTime.UtcNow - _openedAt < TimeSpan.FromSeconds(1.0))
            _revealed = (from, y);
        return y;
    }

    private IEnumerable<PickChip> TagsOnly()
    {
        foreach (var (_, chip) in _tagChips)
            yield return chip;
    }

    private float LayOwnRich(float width)
    {
        bool other = _start!.Slot.ActiveSelf.Value;
        float inner = width - CardPad * 2f;
        float y = other ? CardPad + 28f : CardPad;
        SettingsUI.Place(_access!.Slot, CardPad, y, inner, QuickAccessPicker.Height);
        y += QuickAccessPicker.Height + 8f;
        float half = other ? (inner - 8f) * 0.5f : inner;
        if (other)
            SettingsUI.Place(_start.Slot, CardPad, y, half, BigAction.Height);
        SettingsUI.Place(_options!.Slot, other ? CardPad + half + 8f : CardPad, y, half, BigAction.Height);
        return y + BigAction.Height + CardPad;
    }

    private float LayDoes(float x, float y, float width)
    {
        int count = 0;
        foreach (var action in _does)
            count += action.Slot.ActiveSelf.Value ? 1 : 0;
        if (count == 0)
            return y;
        int columns = width >= 470f ? 3 : 2;
        float cell = (width - 8f * (columns - 1)) / columns;
        int at = 0;
        foreach (var action in _does)
        {
            if (!action.Slot.ActiveSelf.Value)
                continue;
            SettingsUI.Place(action.Slot, at % columns * (cell + 8f), at / columns * (BigAction.Height + 8f), cell, BigAction.Height);
            at++;
        }
        int rows = (count + columns - 1) / columns;
        return Place(_doHost!, x, y, width, rows * BigAction.Height + (rows - 1) * 8f);
    }
}
