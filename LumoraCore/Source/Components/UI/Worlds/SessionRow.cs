// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

// one live session on a world page, everything a person needs to pick it, who hosts it, who may come in, how full it
// is, which friends are inside, its language and mood, where it runs and how far that is. the press says what it does
internal sealed class SessionRow
{
    public const float Height = 68f;
    private const float Inset = 14f;
    private const float ButtonWidth = 128f;
    private const float CountWidth = 70f;
    private const float Face = 26f;
    private const float FaceStep = 30f;
    private const int FacesShown = 3;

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

    private readonly BrowserParts _parts;
    private readonly RoundedPanel _frame;
    private readonly Text _host;
    private readonly ProfileLink _hostLink;
    private readonly Slot _chips;
    private readonly List<Chip> _chipPool = new();
    private readonly Text _line;
    private readonly Text _count;
    private readonly Slot _barFill;
    private readonly RectTransform _barRect;
    private readonly Image _barImage;
    private readonly List<(Slot Slot, PeopleAvatar Face)> _faces = new();
    private readonly PillButton _button;
    private string _facesKey = string.Empty;
    private string _chipsKey = string.Empty;

    public SessionRow(BrowserParts parts, Slot parent, PeoplePictureCache faces)
    {
        _parts = parts;
        Root = parent.AddSlot("Session");
        Root.AttachComponent<RectTransform>();
        Root.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(Root, Height);
        _frame = BrowserParts.Panel(Root, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, DashTheme.OutlineWidth);

        float right = Inset + ButtonWidth + DashTheme.Gap + CountWidth + DashTheme.Gap + FacesShown * FaceStep + DashTheme.Gap;

        var hostSlot = Root.AddSlot("Host");
        var hostRect = hostSlot.AttachComponent<RectTransform>();
        hostRect.AnchorMin.Value = new float2(0f, 1f);
        hostRect.AnchorMax.Value = new float2(0f, 1f);
        hostRect.OffsetMin.Value = new float2(Inset, -34f);
        hostRect.OffsetMax.Value = new float2(Inset + 200f, -10f);
        _host = parts.Label(hostSlot, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold);
        _hostLink = ProfileLink.On(_host);

        _chips = Root.AddSlot("Chips");
        var chipRect = _chips.AttachComponent<RectTransform>();
        chipRect.AnchorMin.Value = new float2(0f, 1f);
        chipRect.AnchorMax.Value = new float2(1f, 1f);
        chipRect.OffsetMin.Value = new float2(Inset + 208f, -33f);
        chipRect.OffsetMax.Value = new float2(-right, -11f);

        var lineSlot = Root.AddSlot("Line");
        var lineRect = lineSlot.AttachComponent<RectTransform>();
        BrowserParts.PinBottom(lineRect, 10f, 20f);
        lineRect.OffsetMin.Value = new float2(Inset, lineRect.OffsetMin.Value.y);
        lineRect.OffsetMax.Value = new float2(-right, lineRect.OffsetMax.Value.y);
        _line = parts.Label(lineSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);

        for (int i = 0; i < FacesShown; i++)
        {
            float x = Inset + ButtonWidth + DashTheme.Gap + CountWidth + DashTheme.Gap + (FacesShown - 1 - i) * FaceStep + Face;
            var slot = SettingsUI.Child(Root, "Face" + i, new float2(1f, 0.5f), new float2(1f, 0.5f),
                new float2(-x, -Face * 0.5f), new float2(-x + Face, Face * 0.5f));
            _faces.Add((slot, PeopleAvatar.Build(slot, parts.FontFor(BrowserParts.Weight.Semibold), Face, 0f, 9f, 11f)));
            slot.ActiveSelf.Value = false;
        }

        var countSlot = Root.AddSlot("Count");
        var countRect = countSlot.AttachComponent<RectTransform>();
        countRect.AnchorMin.Value = new float2(1f, 0.5f);
        countRect.AnchorMax.Value = new float2(1f, 0.5f);
        float countRight = Inset + ButtonWidth + DashTheme.Gap;
        countRect.OffsetMin.Value = new float2(-(countRight + CountWidth), -2f);
        countRect.OffsetMax.Value = new float2(-countRight, 20f);
        _count = parts.Label(countSlot, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold, TextHorizontalAlignment.Center);

        var bar = Root.AddSlot("Bar");
        var barRect = bar.AttachComponent<RectTransform>();
        barRect.AnchorMin.Value = new float2(1f, 0.5f);
        barRect.AnchorMax.Value = new float2(1f, 0.5f);
        barRect.OffsetMin.Value = new float2(-(countRight + CountWidth - 8f), -10f);
        barRect.OffsetMax.Value = new float2(-(countRight + 8f), -6f);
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
        var buttonRect = _button.Root.GetComponent<RectTransform>()!;
        buttonRect.AnchorMin.Value = new float2(1f, 0.5f);
        buttonRect.AnchorMax.Value = new float2(1f, 0.5f);
        buttonRect.OffsetMin.Value = new float2(-(Inset + ButtonWidth), -DashTheme.ControlHeight * 0.5f);
        buttonRect.OffsetMax.Value = new float2(-Inset, DashTheme.ControlHeight * 0.5f);
    }

    public void Destroy()
    {
        if (!Root.IsDestroyed)
            Root.Destroy();
    }

    public void Apply(LiveSession session, JoinBlock block, bool waiting, bool joining, IReadOnlyList<string> shownNames,
        PeoplePictureCache faces, int landed)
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

        ApplyChips(session);
        BrowserParts.SetText(_line, LineFor(session, block, shownNames));
        BrowserParts.SetColor(_line.Color, block is JoinBlock.None or JoinBlock.Full or JoinBlock.AlreadyHere ? DashTheme.TextDim : DashTheme.Warning);
        ApplyFaces(session.Friends, faces, landed);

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
            int listed = System.Math.Min(names.Count, 2);
            var shown = new StringBuilder();
            for (int i = 0; i < listed; i++)
            {
                if (i > 0)
                    shown.Append(", ");
                shown.Append(names[i]);
            }
            int more = System.Math.Max(session.People, names.Count) - listed;
            parts.Add(With(shown.ToString(), System.Math.Max(0, more)).Resolve());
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

    private void ApplyChips(LiveSession session)
    {
        string access = AccessWord(session.Access);
        string key = $"{access}|{session.Language}|{session.Category}|{string.Join(",", session.Moods)}|{session.Mature}";
        if (key == _chipsKey)
            return;
        _chipsKey = key;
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

        while (_chipPool.Count < words.Count)
            _chipPool.Add(_parts.AddChip(_chips, string.Empty, DashTheme.Field, DashTheme.TextDim, 60f));
        float x = 0f;
        for (int i = 0; i < _chipPool.Count; i++)
        {
            var chip = _chipPool[i];
            bool on = i < words.Count;
            BrowserParts.SetActive(chip.Root, on);
            if (!on)
                continue;
            var (text, fill, ink) = words[i];
            chip.Set(text, fill, ink);
            float width = MathF.Max(36f, text.Length * 6.6f + 18f);
            var rect = chip.Root.GetComponent<RectTransform>()!;
            rect.AnchorMin.Value = new float2(0f, 0f);
            rect.AnchorMax.Value = new float2(0f, 1f);
            rect.OffsetMin.Value = new float2(x, 0f);
            rect.OffsetMax.Value = new float2(x + width, 0f);
            x += width + 6f;
        }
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

    private void ApplyFaces(IReadOnlyList<FriendInfo> friends, PeoplePictureCache faces, int landed)
    {
        var signature = new StringBuilder().Append(landed);
        for (int i = 0; i < friends.Count && i < FacesShown; i++)
            signature.Append('|').Append(friends[i].UserId).Append(':').Append(friends[i].AvatarHash);
        string key = signature.ToString();
        if (key == _facesKey)
            return;
        _facesKey = key;
        for (int i = 0; i < _faces.Count; i++)
        {
            bool on = i < friends.Count;
            BrowserParts.SetActive(_faces[i].Slot, on);
            if (!on)
                continue;
            var friend = friends[i];
            _faces[i].Face.Bind(faces, friend.AvatarHash, friend.Username, PeopleFormat.NameColor(friend.NameColor),
                friend.Presence?.Mode, friend.AnimatedPictures);
        }
    }
}
