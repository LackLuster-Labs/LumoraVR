// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldSessionLine
{
    private const float Least = 60f;
    private const float GoWidth = 112f;
    private const float CountWidth = 54f;
    private const float Face = 22f;
    private const float FaceStep = 17f;
    private const int Faces = 3;
    private const float NarrowUnder = 400f;
    private const float Small = 12.5f;
    private const float LineTall = 16.5f;

    private static readonly LocaleText HostedBy = "Worlds.SessionRow.Host".AsLocale("{0}'s session");
    private static readonly LocaleText UnnamedHost = "Worlds.Session.UnnamedHost".AsLocale("(unnamed host)");
    private static readonly LocaleText JoinWord = "Worlds.SessionRow.Join".AsLocale("Join");
    private static readonly LocaleText WaitWord = "Worlds.SessionRow.WaitShort".AsLocale("Wait");
    private static readonly LocaleText WaitTip = "Worlds.SessionRow.Wait".AsLocale("Wait for a place");
    private static readonly LocaleText StopWaitWord = "Worlds.SessionRow.StopWait".AsLocale("Stop waiting");
    private static readonly LocaleText HereWord = "Worlds.SessionRow.Here".AsLocale("Go there");
    private static readonly LocaleText InItWord = "Worlds.Detail.YouAreHere".AsLocale("You are here");
    private static readonly LocaleText CantWord = "Worlds.SessionRow.Cant".AsLocale("Can't join");
    private static readonly LocaleText JoiningWord = "Worlds.SessionRow.Joining".AsLocale("Joining…");
    private static readonly LocaleText AccessAnyone = "Worlds.SessionRow.Access.Anyone".AsLocale("Open to anyone");
    private static readonly LocaleText AccessFriends = "Worlds.SessionRow.Access.Friends".AsLocale("Host's friends");
    private static readonly LocaleText AccessLan = "Worlds.SessionRow.Access.Lan".AsLocale("This network");
    private static readonly LocaleText AccessPrivate = "Worlds.SessionRow.Access.Private".AsLocale("Invite only");
    private static readonly LocaleText Mature = "Worlds.Published.Badge.Mature".AsLocale("18+");
    private static LocaleText With(string names, int more) => "Worlds.SessionRow.With".AsLocale(
        "{1, plural, =0 {with {0}} one {with {0} and # more} other {with {0} and # more}}", names, more);
    private static LocaleText Started(string ago) => "Worlds.SessionRow.Started".AsLocale("started {0}", ago);
    private static LocaleText RegionPing(string region, int ms) => "Worlds.SessionRow.RegionPing".AsLocale("{0} · {1} ms", region, ms);

    public readonly Slot Slot;
    private readonly Text _host;
    private readonly ProfileLink _hostLink;
    private readonly Text _about;
    private readonly Text _where;
    private readonly Text _said;
    private readonly (Slot Slot, QuickFace Face)[] _faces = new (Slot, QuickFace)[Faces];
    private readonly Text _count;
    private readonly RectTransform _fill;
    private readonly RoundedPanel _fillPlate;
    private readonly Slot _countSlot;
    private readonly BigAction _go;
    private readonly Slot _goSlot;
    private readonly Slot _rule;
    private readonly RectTransform _words;

    public LiveSession? Session { get; private set; }
    public float Height { get; private set; } = Least;
    public string SaidShown => _said.Content.Value;
    public BigAction Go => _go;
    public string HostShown => _host.Content.Value;
    public string AboutShown => _about.Content.Value;
    public string WhereShown => _where.Content.Value;
    public string CountShown => _count.Content.Value;

    public WorldSessionLine(Dashboard dash, Slot host, Action<LiveSession> press)
    {
        Slot = host;
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        _rule = SettingsUI.Child(host, "Rule", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -1f), float2.Zero);
        _rule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        var words = SettingsUI.Fill(host, "Words");
        _words = SettingsUI.Rect(words);
        _host = Line(words, "Host", semibold, 14f, DashTheme.Text, 8f, 20f);
        _host.HitTarget.Value = true;
        _hostLink = ProfileLink.On(_host);
        _about = Lines(words, "About", dash.Font.Target, DashTheme.TextDim);
        _where = Lines(words, "Where", dash.Font.Target, DashTheme.TextMuted);
        _said = Lines(words, "Said", dash.Font.Target, DashTheme.TextDim);
        for (int i = 0; i < Faces; i++)
        {
            var slot = SettingsUI.Child(host, "Face" + i, new float2(1f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
            _faces[i] = (slot, new QuickFace(dash, slot, Face, dot: false, behind: BigPaint.Card));
            slot.ActiveSelf.Value = false;
        }
        _countSlot = SettingsUI.Child(host, "Count", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(GoWidth + 14f + CountWidth), -14f), new float2(-(GoWidth + 14f), 14f));
        _count = SettingsUI.Label(_countSlot, "Text", semibold, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Right,
            new float2(0f, 0f), float2.One, new float2(0f, 8f), float2.Zero);
        _count.HitTarget.Value = false;
        var track = SettingsUI.Child(_countSlot, "Track", float2.Zero, new float2(1f, 0f), new float2(4f, 1f), new float2(0f, 4f));
        SettingsUI.Panel(track, DashTheme.Field, color.Transparent, 1.5f);
        var fill = SettingsUI.Child(track, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _fill = SettingsUI.Rect(fill);
        _fillPlate = SettingsUI.Panel(fill, DashTheme.Positive, color.Transparent, 1.5f);
        _goSlot = SettingsUI.Child(host, "Go", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-GoWidth, -16f), new float2(0f, 16f));
        _go = new BigAction(dash, _goSlot, string.Empty, JoinWord, ActionColour.Of(ActionColour.Join), BigAction.Look.Main, () =>
        {
            if (Session is { } session)
                press(session);
        }, centred: true);
    }

    private static Text Line(Slot parent, string name, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, float size, in color ink, float top, float height)
    {
        var text = SettingsUI.Label(parent, name, font, size, ink, TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(top + height)), new float2(0f, -top)).Shrinks();
        text.HitTarget.Value = false;
        return text;
    }

    private static Text Lines(Slot parent, string name, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, in color ink)
    {
        var text = Line(parent, name, font, Small, ink, 0f, LineTall);
        text.AutoSizeHorizontal.Value = false;
        text.WordWrap.Value = true;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    private static float Put(Text text, float top, float room)
    {
        bool any = text.Content.Value.Length > 0;
        ListingStyle.SetActive(text.Slot, any);
        if (!any)
            return top;
        float tall = BigAction.LinesFor(text.Content.Value, Small, room) * LineTall;
        SettingsUI.SetOffsets(SettingsUI.Rect(text.Slot), new float2(0f, -(top + tall + 1f)), new float2(0f, -top));
        return top + tall + 1f;
    }

    // names = friends inside and others who may be named. busy = another join is running
    public void Bind(LiveSession session, JoinBlock block, bool waiting, bool joining, bool busy, IReadOnlyList<string> names, bool first, float width)
    {
        Session = session;
        ListingStyle.SetActive(_rule, !first);
        ListingStyle.SetText(_host, HostedBy.WithArgs(string.IsNullOrEmpty(session.HostName) ? UnnamedHost.Resolve() : session.HostName).Resolve());
        _hostLink.Bind(session.HostUserId, DashTheme.Text);
        ListingStyle.SetText(_about, About(session));
        bool shut = block is not (JoinBlock.None or JoinBlock.Full or JoinBlock.AlreadyHere);
        ListingStyle.SetText(_where, shut ? WorldBrowsingWords.Block(block) : Where(session, names));
        ListingStyle.SetTextColor(_where, shut ? DashTheme.Warning : DashTheme.TextMuted);

        ListingStyle.SetText(_count, session.People + "/" + session.Capacity);
        bool full = session.Capacity > 0 && session.People >= session.Capacity;
        ListingStyle.SetTextColor(_count, full ? DashTheme.Warning : DashTheme.Text);
        SettingsUI.SetAnchors(_fill, float2.Zero, new float2(session.Capacity > 0 ? System.Math.Clamp(session.People / (float)session.Capacity, 0f, 1f) : 0f, 1f));
        SettingsUI.SetFill(_fillPlate, Fullness(session.People, session.Capacity));

        bool narrow = width < NarrowUnder;
        int shown = 0;
        foreach (var friend in session.Friends)
        {
            if (shown >= Faces || narrow)
                break;
            float right = GoWidth + 14f + CountWidth + 8f + shown * FaceStep;
            SettingsUI.SetOffsets(SettingsUI.Rect(_faces[shown].Slot), new float2(-(right + Face), -Face * 0.5f), new float2(-right, Face * 0.5f));
            ListingStyle.SetActive(_faces[shown].Slot, true);
            _faces[shown].Face.Bind(friend);
            shown++;
        }
        for (int i = shown; i < Faces; i++)
        {
            if (!_faces[i].Slot.ActiveSelf.Value)
                continue;
            _faces[i].Face.Clear();
            ListingStyle.SetActive(_faces[i].Slot, false);
        }
        ListingStyle.SetText(_said, session.Description?.ReplaceLineEndings(" ").Trim() ?? string.Empty);
        float beside = GoWidth + 14f + CountWidth + 10f + (shown > 0 ? Face + (shown - 1) * FaceStep + 4f : 0f);
        SettingsUI.SetOffsets(_words, float2.Zero, new float2(-beside, 0f));
        float room = MathF.Max(80f, width - beside);
        Height = MathF.Max(Least, Put(_said, Put(_where, Put(_about, 28f, room), room), room) + 8f);

        bool here = session.IsOpenHere || block == JoinBlock.AlreadyHere;
        bool inFront = here && QuickWorldJoin.InFront(session);
        _go.Set(inFront ? InItWord : here ? HereWord : joining ? JoiningWord : waiting ? StopWaitWord : shut ? CantWord : block == JoinBlock.Full || !session.HasSpace ? WaitWord : JoinWord,
            look: waiting || here ? BigAction.Look.Plain : BigAction.Look.Main);
        bool live = !inFront && !joining && !shut && (!busy || waiting);
        _go.SetAvailable(live, shut ? WorldBrowsingWords.Block(block) : block == JoinBlock.Full && !waiting ? WaitTip.Resolve() : string.Empty);
    }

    private static string About(LiveSession session)
    {
        var words = new List<string>(6);
        if (session.Mature)
            words.Add(Mature.Resolve());
        words.Add(AccessWord(session.Access, session.MembersOnly));
        if (session.Language.Length > 0)
            words.Add(WorldBrowsingWords.Language(session.Language));
        if (session.Category.Length > 0)
            words.Add(WorldBrowsingWords.Category(session.Category));
        foreach (var mood in session.Moods)
            words.Add(WorldBrowsingWords.Mood(mood));
        return string.Join(", ", words);
    }

    private static string Where(LiveSession session, IReadOnlyList<string> names)
    {
        var parts = new List<string>(4);
        if (names.Count > 0)
            parts.Add(With(names.Count == 1 ? names[0] : names[0] + ", " + names[1], System.Math.Max(0, names.Count - 2)).Resolve());
        if (session.Region.Length > 0)
            parts.Add(session.PingMs is { } ms ? RegionPing(WorldBrowsingWords.Region(session.Region), ms).Resolve() : WorldBrowsingWords.Region(session.Region));
        if (session.StartedUtc is { } started)
            parts.Add(Started(WorldAgo.Of(DateTime.UtcNow - started)).Resolve());
        return string.Join(", ", parts);
    }

    // a members only group session lists as Public, its access tag says who it really takes - xlinka
    internal static string AccessWord(SessionVisibility access, bool membersOnly = false) => (membersOnly ? AccessLabels.MembersOnly : access switch
    {
        SessionVisibility.Private => AccessPrivate,
        SessionVisibility.LAN => AccessLan,
        SessionVisibility.Contacts => AccessFriends,
        _ => AccessAnyone,
    }).Resolve();

    public static int Rank(LiveSession a, LiveSession b)
    {
        int friends = b.Friends.Count.CompareTo(a.Friends.Count);
        if (friends != 0)
            return friends;
        int room = b.HasSpace.CompareTo(a.HasSpace);
        if (room != 0)
            return room;
        int busy = b.People.CompareTo(a.People);
        return busy != 0 ? busy : string.Compare(a.SessionId, b.SessionId, StringComparison.Ordinal);
    }

    private static color Fullness(int people, int most)
    {
        if (most <= 0)
            return DashTheme.TextMuted;
        if (people >= most)
            return DashTheme.Negative;
        return people >= most * 0.75f ? DashTheme.Warning : DashTheme.Positive;
    }
}
