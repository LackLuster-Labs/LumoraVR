// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class BigHomePage
{
    private const string WelcomeId = "welcome";
    private const float WelcomeHeight = 84f;
    private const float CountHeight = 62f;
    private const float CountHeightStacked = 48f;
    private const float CountGap = 10f;
    private const float StackUnder = 560f;
    private const float FaceSize = 60f;
    private const float PersonWidth = 92f;
    private const float PersonPitch = 106f;
    private const float PeopleHeight = 130f;
    private const float PeoplePad = 14f;
    private const float CardGap = 10f;
    private const float CardHeight = 156f;
    private const float CardLeast = 150f;
    private const int MostAcross = 4;
    private const float NoteHeight = 104f;

    private sealed class Count
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Text Number = null!;
        public Text Words = null!;
        public color Hue;
        public bool Hovered;
        public int Shown = -1;
    }

    private sealed class Person
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public QuickFace Face = null!;
        public Text Name = null!;
        public Text Where = null!;
        public FriendInfo? Friend;
    }

    private sealed class Note
    {
        public Slot Slot = null!;
        public Text Words = null!;
        public readonly Slot?[] Buttons = new Slot?[2];
    }

    private readonly Count[] _counts = new Count[3];
    private readonly List<Person> _people = new();
    private readonly List<FriendInfo> _online = new();
    private Slot? _peopleCard;
    private Note? _peopleNote;
    private int _peopleFit = 10;
    private readonly List<QuickWorldCard> _cards = new();
    private IReadOnlyList<QuickWorldEntry> _places = Array.Empty<QuickWorldEntry>();
    private Text? _placesHeading;
    private Slot? _placesHost;
    private Note? _placesNote;
    private bool _placesBeen;
    private int _placesSeen = -1;
    private int _cardsAcross = MostAcross;
    private int _cardRows = 1;
    private float _cardWidth = 266f;

    internal int CountShown(int index) => _counts[index].Shown;
    internal Slot CountSlot(int index) => _counts[index].Slot;
    internal string CountWords(int index) => _counts[index].Words.Content.Value;
    internal int PeopleShown => _people.FindAll(p => p.Slot.ActiveSelf.Value).Count;
    internal Slot? PersonSlot(string accountId) => _people.Find(p => p.Slot.ActiveSelf.Value && p.Friend?.UserId == accountId)?.Slot;
    internal string PeopleNoteShown => _peopleNote is { Slot.ActiveSelf.Value: true } note ? note.Words.Content.Value : string.Empty;
    internal string PlacesNoteShown => _placesNote is { Slot.ActiveSelf.Value: true } note ? note.Words.Content.Value : string.Empty;
    internal string PlacesHeadingShown => _placesHeading?.Content.Value ?? string.Empty;
    internal IReadOnlyList<QuickWorldCard> PlaceCards => _cards.FindAll(c => c.Slot.ActiveSelf.Value);

    private void BuildWelcome(Dashboard dash, Slot host)
    {
        SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var glyph = SettingsUI.Child(host, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(20f, -17f), new float2(54f, 17f)).AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider("friends");
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = ActionColour.Of(ActionColour.Friends);
        var words = SettingsUI.Label(host, "Words", Semibold(dash), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(72f, 8f), new float2(-190f, -8f));
        words.WordWrap.Value = true;
        words.HitTarget.Value = false;
        LocaleTextRegistry.Bind(words, BigHomeLocale.SignInWords);
        var row = QuickCentre.Row(SettingsUI.Child(host, "Button", new float2(1f, 0f), float2.One, new float2(-190f, 0f), float2.Zero), "Row", 8f, MainAxisAlignment.End, 0f, 18f);
        QuickButton.InRow(dash, row, "SignIn", null, QuickLocale.SignIn, QuickButton.Look.Accent, SignIn);
    }

    private void SignIn()
    {
        if (Dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            Dash?.TopBar?.Account?.OpenSignInDialog();
    }

    private void BuildCounts(Dashboard dash, Slot host)
    {
        BuildCount(dash, host, 0, "friends", ActionColour.Friends, () => Menu?.OpenSocial(QuickMenu.SocialSection.Friends));
        BuildCount(dash, host, 1, "chat", ActionColour.Messages, () => Menu?.OpenSocial(QuickMenu.SocialSection.Messages));
        BuildCount(dash, host, 2, "plus", ActionColour.Requests, () => Menu?.OpenSocial(QuickMenu.SocialSection.Requests));
    }

    private void BuildCount(Dashboard dash, Slot host, int index, string icon, int colour, Action press)
    {
        var slot = SettingsUI.Child(host, "Count" + index, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var count = _counts[index] = new Count { Slot = slot, Hue = ActionColour.Of(colour), Plate = SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard) };
        var row = QuickCentre.Row(slot, "Group", 12f, MainAxisAlignment.Start, 14f, 12f);
        QuickCentre.Glyph(row, dash, "Glyph", icon, 22f, count.Hue);
        count.Number = QuickCentre.Word(row, "Number", Bold(dash), 20f, DashTheme.Text, TextHorizontalAlignment.Left);
        count.Words = QuickCentre.Word(row, "Words", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left);
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => { count.Hovered = true; Paint(count); };
        button.HoverExited += _ => { count.Hovered = false; Paint(count); };
    }

    private static void Paint(Count count)
    {
        bool some = count.Shown > 0;
        SettingsUI.SetPaint(count.Plate, count.Hovered ? BigPaint.CardHover : BigPaint.Card, count.Hovered ? BigPaint.SoftRim(count.Hue) : BigPaint.CardRim);
        ListingStyle.SetTextColor(count.Number, some ? DashTheme.Text : DashTheme.TextDim);
    }

    private void ReadCounts(Lumora.Core.Social.ISocialService? social)
    {
        int online = 0;
        int requests = 0;
        if (social != null)
        {
            foreach (var friend in social.Friends)
            {
                if (friend.Presence.IsOnline)
                    online++;
            }
            foreach (var request in social.Requests)
            {
                if (request.Incoming)
                    requests++;
            }
        }
        Set(_counts[0], online, BigHomeLocale.FriendOnline, BigHomeLocale.FriendsOn);
        Set(_counts[1], social?.UnreadTotal ?? 0, BigHomeLocale.NewMessage, BigHomeLocale.NewMessages);
        Set(_counts[2], requests, BigHomeLocale.FriendRequest, BigHomeLocale.FriendRequests);
    }

    private static void Set(Count count, int value, in LocaleText one, in LocaleText many)
    {
        if (value == count.Shown)
            return;
        bool wasOne = count.Shown == 1;
        bool first = count.Shown < 0;
        count.Shown = value;
        ListingStyle.SetText(count.Number, value > 999 ? "999+" : value.ToString());
        if (first || wasOne != (value == 1))
            LocaleTextRegistry.Bind(count.Words, value == 1 ? one : many);
        Paint(count);
    }

    private void BuildFriends(Dashboard dash, Slot host)
    {
        Head(dash, host, BigHomeLocale.FriendsOnline, BigHomeLocale.SeeAll, () => Menu?.OpenSocial(QuickMenu.SocialSection.Where));
        _peopleCard = SettingsUI.Fill(host, "Card", 0f, 0f, 0f, HeadingHeight + HeadingGap);
        _peopleCard.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_peopleCard, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _peopleNote = BuildNote(dash, _peopleCard, (BigHomeLocale.FindPeople, "friends", () => Menu?.OpenSocial(QuickMenu.SocialSection.Friends)),
            (QuickLocale.PeopleHere, "session", () => Menu?.OpenSocial(QuickMenu.SocialSection.Here)));
    }

    private Text Head(Dashboard dash, Slot host, in LocaleText title, in LocaleText link, Action follow)
    {
        var text = SettingsUI.Label(host, "Heading", Bold(dash), 16f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -HeadingHeight), new float2(-170f, 0f), shrinkToFit: true);
        text.HitTarget.Value = false;
        text.AutoSizeFloor.Value = LeastText;
        LocaleTextRegistry.Bind(text, title);
        var slot = SettingsUI.Child(host, "Link", new float2(1f, 1f), new float2(1f, 1f), new float2(-160f, -(HeadingHeight + 4f)), new float2(0f, 4f));
        var word = SettingsUI.FillLabel(slot, "Text", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right, shrinkToFit: true);
        word.AutoSizeFloor.Value = LeastText;
        word.HitTarget.Value = false;
        LocaleTextRegistry.Bind(word, link);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => follow();
        button.HoverEntered += _ => ListingStyle.SetTextColor(word, DashTheme.Text);
        button.HoverExited += _ => ListingStyle.SetTextColor(word, DashTheme.TextDim);
        return text;
    }

    private Note BuildNote(Dashboard dash, Slot host, params (LocaleText Word, string Icon, Action Press)[] buttons)
    {
        var note = new Note { Slot = SettingsUI.Fill(host, "Note") };
        note.Slot.AttachComponent<DrawBatchRoot>();
        note.Words = SettingsUI.Label(note.Slot, "Words", Regular(dash), 14f, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(16f, 4f), new float2(-16f, 30f), shrinkToFit: true);
        note.Words.HitTarget.Value = false;
        note.Words.AutoSizeFloor.Value = LeastText;
        var row = QuickCentre.Row(SettingsUI.Child(note.Slot, "Buttons", new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(0f, -38f), new float2(0f, -4f)), "Row", 8f);
        for (int i = 0; i < buttons.Length; i++)
            note.Buttons[i] = QuickButton.InRow(dash, row, "Button" + i, buttons[i].Icon, buttons[i].Word, QuickButton.Look.Plain, buttons[i].Press).Slot;
        note.Slot.ActiveSelf.Value = false;
        return note;
    }

    private void ReadFriends(Lumora.Core.Social.ISocialService? social)
    {
        if (_peopleCard == null || Dash is not { } dash)
            return;
        _online.Clear();
        if (social != null)
        {
            foreach (var friend in social.Friends)
            {
                if (friend.Presence.IsOnline)
                    _online.Add(friend);
            }
        }
        _online.Sort(static (a, b) =>
        {
            if (a.Pinned != b.Pinned)
                return a.Pinned ? -1 : 1;
            bool reachA = PeopleFormat.InWorld(a.Presence) && !a.Presence.IsPrivate;
            bool reachB = PeopleFormat.InWorld(b.Presence) && !b.Presence.IsPrivate;
            return reachA != reachB ? reachA ? -1 : 1 : string.Compare(a.Username, b.Username, StringComparison.CurrentCultureIgnoreCase);
        });
        int shown = System.Math.Min(_online.Count, _peopleFit);
        while (_people.Count < shown)
            _people.Add(MakePerson(dash));
        for (int i = 0; i < _people.Count; i++)
        {
            var person = _people[i];
            ListingStyle.SetActive(person.Slot, i < shown);
            if (i >= shown)
                continue;
            var friend = person.Friend = _online[i];
            SettingsUI.SetOffsets(SettingsUI.Rect(person.Slot), new float2(PeoplePad + i * PersonPitch, 6f), new float2(PeoplePad + i * PersonPitch + PersonWidth, -6f));
            person.Face.Bind(friend);
            ListingStyle.SetText(person.Name, friend.Username);
            ListingStyle.SetText(person.Where, friend.Presence.IsPrivate ? BigHomeLocale.Private.Resolve()
                : !string.IsNullOrEmpty(friend.Presence.WorldName) ? friend.Presence.WorldName! : PeopleFormat.StatusLabel(friend.Presence.Mode));
        }
        bool none = shown == 0;
        ListingStyle.SetActive(_peopleNote!.Slot, none);
        if (!none)
            return;
        bool ready = social is { IsReady: true };
        bool alone = ready && social!.Friends.Count == 0;
        ListingStyle.SetText(_peopleNote.Words, (!ready ? QuickEditLocale.Looking : alone ? BigHomeLocale.NoFriendsYet : QuickLocale.NobodyOnline).Resolve());
        ListingStyle.SetActive(_peopleNote.Buttons[0]!, alone);
        ListingStyle.SetActive(_peopleNote.Buttons[1]!, ready);
    }

    private Person MakePerson(Dashboard dash)
    {
        var slot = SettingsUI.Child(_peopleCard!, "Person" + _people.Count, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var person = new Person { Slot = slot, Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusCard) };
        var face = SettingsUI.Child(slot, "Face", new float2(0.5f, 1f), new float2(0.5f, 1f), new float2(-FaceSize * 0.5f, -(8f + FaceSize)), new float2(FaceSize * 0.5f, -8f));
        person.Face = new QuickFace(dash, face, FaceSize, behind: BigPaint.Card);
        person.Name = SettingsUI.Label(slot, "Name", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(8f + FaceSize + 24f)), new float2(-2f, -(8f + FaceSize + 7f)), shrinkToFit: true);
        person.Name.AutoSizeFloor.Value = LeastText;
        person.Name.HitTarget.Value = false;
        person.Where = SettingsUI.Label(slot, "Where", Regular(dash), LeastText, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(8f + FaceSize + 41f)), new float2(-2f, -(8f + FaceSize + 25f)));
        person.Where.HitTarget.Value = false;
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        button.Clicked += (_, _) =>
        {
            if (person.Friend != null)
                Menu?.OpenPerson(person.Friend.UserId);
        };
        button.HoverEntered += _ => SettingsUI.SetFill(person.Plate, BigPaint.CardHover);
        button.HoverExited += _ => SettingsUI.SetFill(person.Plate, color.Transparent);
        return person;
    }

    private void BuildPlaces(Dashboard dash, Slot host)
    {
        _placesHeading = Head(dash, host, BigHomeLocale.GoBackTo, BigHomeLocale.SeeAllWorlds, () => Menu?.OpenBig(QuickMenu.BigTab.Worlds));
        _placesHost = SettingsUI.Fill(host, "Cards", 0f, 0f, 0f, HeadingHeight + HeadingGap);
        var card = SettingsUI.Child(host, "NoteCard", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(HeadingHeight + HeadingGap + NoteHeight)), new float2(0f, -(HeadingHeight + HeadingGap)));
        SettingsUI.Panel(card, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _placesNote = BuildNote(dash, card, (QuickEditLocale.GoHome, "home", () => QuickActions.GoHome()), (QuickEditLocale.StartWorld, "new-world", () => Menu?.StartWorld()));
    }

    private void ReadPlaces()
    {
        if (_placesHost == null || Menu?.WorldFeed is not { } feed || Dash is not { } dash)
            return;
        _placesSeen = feed.Version;
        int room = _cardsAcross * _cardRows;
        IReadOnlyList<QuickWorldEntry> places = feed.GoBackTo(room);
        bool been = places.Count > 0;
        bool looking = false;
        if (!been)
        {
            var was = feed.StateOf(QuickWorldFeed.List.Been);
            looking = was == QuickWorldFeed.State.Loading;
            if (!looking)
            {
                feed.Show(QuickWorldFeed.List.Popular);
                places = Elsewhere(feed, room);
                looking = places.Count == 0 && (feed.StateOf(QuickWorldFeed.List.Open) == QuickWorldFeed.State.Loading
                    || feed.StateOf(QuickWorldFeed.List.Popular) == QuickWorldFeed.State.Loading);
            }
        }
        if (been != _placesBeen || _places.Count == 0)
        {
            _placesBeen = been;
            LocaleTextRegistry.Bind(_placesHeading, been || looking && _signedIn == true ? BigHomeLocale.GoBackTo : BigHomeLocale.PlacesToGo);
        }
        bool counted = places.Count == 0 != (_places.Count == 0);
        _places = places;
        while (_cards.Count < places.Count)
        {
            var slot = SettingsUI.Child(_placesHost, "World" + _cards.Count, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
            _cards.Add(new QuickWorldCard(dash, slot, entry => Menu?.OpenWorld(entry)));
        }
        for (int i = 0; i < _cards.Count; i++)
        {
            ListingStyle.SetActive(_cards[i].Slot, i < places.Count);
            if (i >= places.Count)
                continue;
            PlaceCard(i);
            _cards[i].Bind(places[i], feed, been && places[i].Recent is { } visit ? QuickWorldWords.VisitedLine(visit.VisitedAt) : QuickWorldWords.CreatorLine(places[i]));
        }
        bool none = places.Count == 0;
        ListingStyle.SetActive(_placesNote!.Slot.Parent!, none);
        ListingStyle.SetActive(_placesNote.Slot, none);
        if (none)
        {
            bool offline = !looking && feed.StateOf(QuickWorldFeed.List.Popular) == QuickWorldFeed.State.Offline;
            ListingStyle.SetActive(_placesNote.Buttons[0]!, !QuickActions.AtHome);
            ListingStyle.SetText(_placesNote.Words, (looking ? QuickEditLocale.Looking : offline ? BigHomeLocale.WorldsOffline : BigHomeLocale.NoPlaces).Resolve());
        }
        if (counted)
            _stale = true;
    }

    private static List<QuickWorldEntry> Elsewhere(QuickWorldFeed feed, int most)
    {
        var list = new List<QuickWorldEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var from in new[] { QuickWorldFeed.List.Open, QuickWorldFeed.List.Popular })
        {
            foreach (var entry in feed.Entries(from))
            {
                if (list.Count >= most)
                    return list;
                if (seen.Add(entry.Key))
                    list.Add(entry);
            }
        }
        return list;
    }

    private void PlaceCard(int index)
        => SettingsUI.Place(_cards[index].Slot, index % _cardsAcross * (_cardWidth + CardGap), index / _cardsAcross * (CardHeightNow + CardGap), _cardWidth, CardHeightNow);

    private float CardHeightNow => MathF.Min(CardHeight, QuickWorldCard.HeightFor(_cardWidth));

    private void RefreshPictures()
    {
        foreach (var card in _cards)
        {
            if (card.Slot.ActiveSelf.Value)
                card.RefreshPicture();
        }
    }

    private void LayInside()
    {
        _parts[WelcomeId].Height = WelcomeHeight;

        bool stacked = _width < StackUnder;
        float height = stacked ? CountHeightStacked : CountHeight;
        float width = stacked ? _width : (_width - CountGap * 2f) / 3f;
        for (int i = 0; i < _counts.Length; i++)
            SettingsUI.Place(_counts[i].Slot, stacked ? 0f : i * (width + CountGap), stacked ? i * (height + CountGap) : 0f, width, height);
        _parts[Counts].Height = stacked ? height * 3f + CountGap * 2f : height;

        int fit = System.Math.Max(1, (int)((_width - PeoplePad * 2f + PersonPitch - PersonWidth) / PersonPitch));
        if (fit != _peopleFit)
        {
            _peopleFit = fit;
            ReadFriends(Social);
        }
        _parts[Friends].Height = HeadingHeight + HeadingGap + PeopleHeight;

        int across = System.Math.Clamp((int)((_width + CardGap) / (CardLeast + CardGap)), 1, MostAcross);
        int rows = across < 3 || _shown.Contains(WelcomeId) ? 2 : 1;
        float cell = (_width - CardGap * (across - 1)) / across;
        if (across != _cardsAcross || rows != _cardRows || MathF.Abs(cell - _cardWidth) > 0.01f)
        {
            _cardsAcross = across;
            _cardRows = rows;
            _cardWidth = cell;
            ReadPlaces();
            _stale = false;
        }
        int filled = (_places.Count + across - 1) / across;
        _parts[Places].Height = HeadingHeight + HeadingGap + (filled == 0 ? NoteHeight : filled * (CardHeightNow + CardGap) - CardGap);
    }
}
