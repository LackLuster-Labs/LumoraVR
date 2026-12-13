// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud;

namespace Lumora.Core.Components.UI.Worlds;

// one live session on a world page, everything a person needs to pick it, who hosts it, who may come in, how full it
// is, which friends are inside, its language and mood, where it runs and how far that is. the press says what it does
internal sealed class SessionRow
{
    private const float Inset = 14f;
    private const float ButtonWidth = 128f;
    private const float CountWidth = 70f;

    private static readonly LocaleText HostedBy = "Worlds.SessionRow.Host".AsLocale("{0}'s session");
    private static readonly LocaleText UnnamedHost = "Worlds.Session.UnnamedHost".AsLocale("(unnamed host)");
    private static readonly LocaleText JoinWord = "Worlds.SessionRow.Join".AsLocale("Join");
    private static readonly LocaleText WaitWord = "Worlds.SessionRow.Wait".AsLocale("Wait for a place");
    private static readonly LocaleText StopWaitWord = "Worlds.SessionRow.StopWait".AsLocale("Stop waiting");
    private static readonly LocaleText HereWord = "Worlds.SessionRow.Here".AsLocale("Go there");
    private static readonly LocaleText CantWord = "Worlds.SessionRow.Cant".AsLocale("Can't join");
    private static readonly LocaleText JoiningWord = "Worlds.SessionRow.Joining".AsLocale("Joining…");
    private static readonly LocaleText Count = "Worlds.SessionRow.Count".AsLocale("{0}/{1}");

    private static LocaleText With(string names, int more) => "Worlds.SessionRow.With".AsLocale(
        "{1, plural, =0 {with {0}} one {with {0} and # more} other {with {0} and # more}}", names, more);

    private static LocaleText Started(string ago) => "Worlds.SessionRow.Started".AsLocale("started {0}", ago);

    private static LocaleText RegionPing(string region, int ms) => "Worlds.SessionRow.RegionPing".AsLocale("{0} · {1} ms", region, ms);

    public readonly Slot Root;
    public LiveSession? Session;
    public Action<LiveSession>? Pressed;

    private readonly RoundedPanel _frame;
    private readonly Text _host;
    private readonly ProfileLink _hostLink;
    private readonly ChipFlow _chips;
    private readonly SessionFriends _friends;
    private readonly Slot _lineSlot;
    private readonly Text _line;
    private readonly Text _count;
    private readonly Slot _barFill;
    private readonly RectTransform _barRect;
    private readonly Image _barImage;
    private readonly PillButton _button;

    public SessionRow(BrowserParts parts, Slot parent, PeoplePictureCache faces)
    {
        Root = BrowserParts.Child(parent, "Session");
        Root.AttachComponent<DrawBatchRoot>();
        _frame = BrowserParts.Panel(Root, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, DashTheme.OutlineWidth);
        var row = Root.AttachComponent<HorizontalLayout>();
        row.PaddingLeft.Value = row.PaddingRight.Value = Inset;
        row.PaddingTop.Value = row.PaddingBottom.Value = 10f;
        row.Spacing.Value = DashTheme.Gap;
        row.StretchWidth.Value = row.StretchHeight.Value = false;
        row.CrossAlignment.Value = LayoutAlignment.Center;

        var details = BrowserParts.Child(Root, "Details");
        var column = details.AttachComponent<VerticalLayout>();
        column.Spacing.Value = 4f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        // Reserve room for the count and Join. Let the column measure its own height after wrapping.
        var flexible = BrowserParts.Flex(details, 1f, 0f);
        flexible.Precedence.Value = 0;
        flexible.MinWidth.Value = flexible.PreferredWidth.Value = 96f;

        _chips = new ChipFlow(parts, details, "Heading");
        var hostSlot = BrowserParts.Child(_chips.Root, "Host");
        BrowserParts.Size(hostSlot, 200f, 24f);
        _host = parts.Label(hostSlot, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold);
        _hostLink = ProfileLink.On(_host);

        _lineSlot = BrowserParts.Child(details, "Line");
        BrowserParts.Height(_lineSlot, 20f);
        _line = parts.Label(_lineSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        _friends = new SessionFriends(parts, details, faces);

        var capacity = BrowserParts.Child(Root, "Capacity");
        BrowserParts.Size(capacity, CountWidth, DashTheme.ControlHeight).MinWidth.Value = 50f;
        var countSlot = capacity.AddSlot("Count");
        BrowserParts.PinTop(countSlot.AttachComponent<RectTransform>(), 0f, 22f);
        _count = parts.Label(countSlot, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold, TextHorizontalAlignment.Center);

        var bar = capacity.AddSlot("Bar");
        BrowserParts.PinBottom(bar.AttachComponent<RectTransform>(), 4f, 4f, 8f);
        BrowserParts.Panel(bar, new color(1f, 1f, 1f, 0.08f), 2f);
        _barFill = bar.AddSlot("Fill");
        _barRect = _barFill.AttachComponent<RectTransform>();
        _barRect.AnchorMin.Value = float2.Zero;
        _barRect.AnchorMax.Value = new float2(0f, 1f);
        _barRect.OffsetMin.Value = float2.Zero;
        _barRect.OffsetMax.Value = float2.Zero;
        _barImage = _barFill.AttachComponent<Image>();

        _button = parts.AddButton(Root, JoinWord.Resolve(), ButtonWidth, DashTheme.ControlHeight, DashTheme.Accent, DashTheme.AccentHover,
            DashTheme.AccentPressed, DashTheme.OnAccent, BrowserParts.Weight.Semibold, () =>
            {
                if (Session != null)
                    Pressed?.Invoke(Session);
            });
        _button.Text.Size.Value = DashTheme.FontSmall;
        _button.Root.GetComponent<LayoutElement>()!.MinWidth.Value = 72f;
    }

    public void Destroy()
    {
        if (!Root.IsDestroyed)
            Root.Destroy();
    }

    public bool Apply(LiveSession session, JoinBlock block, bool waiting, bool joining, IReadOnlyList<string> shownNames, int landed)
    {
        Session = session;
        string host = string.IsNullOrEmpty(session.HostName) ? UnnamedHost.Resolve() : session.HostName;
        BrowserParts.SetText(_host, BrowserParts.Truncate(HostedBy.WithArgs(host).Resolve(), 30));
        _hostLink.Bind(session.HostUserId, DashTheme.Text);
        BrowserParts.SetText(_count, Count.WithArgs(session.People, session.Capacity).Resolve());
        float share = session.Capacity > 0 ? System.Math.Clamp(session.People / (float)session.Capacity, 0f, 1f) : 0f;
        var anchor = new float2(share, 1f);
        if (_barRect.AnchorMax.Value != anchor)
            _barRect.AnchorMax.Value = anchor;
        BrowserParts.SetColor(_barImage.Tint, ActionPaint.Fullness(session.People, session.Capacity));

        bool resized = ApplyChips(session);
        var line = LineFor(session, block, shownNames);
        resized |= _lineSlot.ActiveSelf.Value != (line.Length > 0);
        BrowserParts.SetActive(_lineSlot, line.Length > 0);
        BrowserParts.SetText(_line, line);
        BrowserParts.SetColor(_line.Color, block is JoinBlock.None or JoinBlock.Full or JoinBlock.AlreadyHere ? DashTheme.TextDim : DashTheme.Warning);
        resized |= _friends.Apply(session.Friends, landed);

        bool friends = session.Friends.Count > 0;
        BrowserParts.SetOutline(_frame, session.IsOpenHere ? DashTheme.Positive.WithAlpha(0.7f) : friends ? DashTheme.Accent.WithAlpha(0.6f) : DashTheme.Outline,
            session.IsOpenHere || friends ? 1.5f : DashTheme.OutlineWidth);

        if (session.IsOpenHere || block == JoinBlock.AlreadyHere)
        {
            _button.SetEnabled(true);
            _button.SetLabel(HereWord.Resolve());
            ActionPaint.Soft(_button, ActionColour.Focus);
        }
        else if (joining)
        {
            _button.SetEnabled(false);
            _button.SetLabel(JoiningWord.Resolve());
        }
        else if (waiting)
        {
            _button.SetEnabled(true);
            _button.SetLabel(StopWaitWord.Resolve());
            ActionPaint.Plain(_button);
        }
        else if (block == JoinBlock.Full || !session.HasSpace)
        {
            _button.SetEnabled(true);
            _button.SetLabel(WaitWord.Resolve());
            ActionPaint.Soft(_button, ActionColour.Join);
        }
        else if (block != JoinBlock.None)
        {
            _button.SetEnabled(false);
            _button.SetLabel(CantWord.Resolve());
        }
        else
        {
            _button.SetEnabled(true);
            _button.SetLabel(JoinWord.Resolve());
            ActionPaint.Solid(_button, ActionColour.Join);
        }
        return resized;
    }

    public string ButtonLabel => _button.Text?.Content.Value ?? string.Empty;

    public bool ButtonEnabled => _button.Enabled;

    public Slot ButtonSlot => _button.Root;

    private static string LineFor(LiveSession session, JoinBlock block, IReadOnlyList<string> names)
    {
        var parts = new List<string>(4);
        if (block is not (JoinBlock.None or JoinBlock.Full or JoinBlock.AlreadyHere))
            parts.Add(WorldBrowsingWords.Block(block));
        if (names.Count > 0)
        {
            string shown = names.Count == 1 ? names[0] : names[0] + ", " + names[1];
            parts.Add(With(shown, System.Math.Max(0, names.Count - 2)).Resolve());
        }
        if (session.Region.Length > 0)
            parts.Add(session.PingMs is { } ms
                ? RegionPing(WorldBrowsingWords.Region(session.Region), ms).Resolve()
                : WorldBrowsingWords.Region(session.Region));
        if (session.StartedUtc is { } started)
            parts.Add(Started(Ago(DateTime.UtcNow - started)).Resolve());
        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(session.Description))
            parts.Add(session.Description);
        return string.Join(" · ", parts);
    }

    internal static string Ago(TimeSpan span) => span.TotalMinutes < 1 ? AgoNow.Resolve()
        : span.TotalHours < 1 ? AgoMinutes((int)span.TotalMinutes).Resolve()
        : span.TotalDays < 1 ? AgoHours((int)span.TotalHours).Resolve()
        : AgoDays((int)span.TotalDays).Resolve();

    private static readonly LocaleText AgoNow = "Worlds.Ago.Now".AsLocale("just now");
    private static LocaleText AgoMinutes(int n) => "Worlds.Ago.Minutes".AsLocale("{0, plural, one {# minute ago} other {# minutes ago}}", n);
    private static LocaleText AgoHours(int n) => "Worlds.Ago.Hours".AsLocale("{0, plural, one {# hour ago} other {# hours ago}}", n);
    private static LocaleText AgoDays(int n) => "Worlds.Ago.Days".AsLocale("{0, plural, one {# day ago} other {# days ago}}", n);

    private bool ApplyChips(LiveSession session)
    {
        string access = AccessWord(session.Access);
        var words = new List<(string Text, color Fill, color Ink)>(6);
        if (session.Mature)
            words.Add((WorldCard.MatureWord.Resolve(), WorldCard.MatureFill, DashTheme.OnAccent));
        words.Add((access, DashTheme.Field, DashTheme.TextDim));
        if (session.Language.Length > 0)
            words.Add((WorldBrowsingWords.Language(session.Language), DashTheme.AccentSoft, DashTheme.Text));
        if (session.Category.Length > 0)
            words.Add((WorldBrowsingWords.Category(session.Category), DashTheme.Field, DashTheme.Text));
        foreach (var mood in session.Moods)
            words.Add((WorldBrowsingWords.Mood(mood), DashTheme.Field, DashTheme.TextDim));

        return _chips.Apply(words);
    }

    private static readonly LocaleText AccessAnyone = "Worlds.SessionRow.Access.Anyone".AsLocale("Open to anyone");
    private static readonly LocaleText AccessFriends = "Worlds.SessionRow.Access.Friends".AsLocale("Host's friends");
    private static readonly LocaleText AccessLan = "Worlds.SessionRow.Access.Lan".AsLocale("This network");
    private static readonly LocaleText AccessPrivate = "Worlds.SessionRow.Access.Private".AsLocale("Invite only");

    internal static string AccessWord(SessionVisibility access) => (access switch
    {
        SessionVisibility.Private => AccessPrivate,
        SessionVisibility.LAN => AccessLan,
        SessionVisibility.Contacts => AccessFriends,
        _ => AccessAnyone,
    }).Resolve();
}
