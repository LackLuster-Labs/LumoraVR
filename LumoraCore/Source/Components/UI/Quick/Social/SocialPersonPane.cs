// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.Network;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one person's own page. everything rare sits under More and your own page has the editor instead - xlinka
internal sealed class SocialPersonPane
{
    private const float LeftWidth = 270f;
    private const float Gap = 14f;
    private const float StackUnder = 600f;
    private const float TightUnder = 440f;
    private const float Picture = 120f;
    // with a banner half of the face overlaps it
    private const float BannerTall = 92f;
    private const float BannerInset = 5f;
    private const float BannerPicture = 104f;
    private const float BannerFree = 22f;

    private readonly BigSocialPage _page;
    private readonly Dashboard _dash;
    private readonly SocialDesk _desk;
    // in a big dash window it shows everything, see IPageFrame
    private readonly bool _rich;
    private readonly SocialBanner? _banner;
    private readonly Text? _clock;
    private readonly Slot? _ageCard;
    private readonly Text? _age;
    private readonly BigPane _pane;
    private readonly RectTransform _left;
    private readonly RectTransform _right;
    private readonly QuickFace _face;
    private readonly Text _name;
    private readonly Text _pronouns;
    private readonly RoundedPanel _dot;
    private readonly Slot _modeRow;
    private readonly Text _mode;
    private readonly Text _said;
    private readonly Slot _tagRow;
    private readonly List<(Slot Slot, RoundedPanel Plate, Text Word)> _tags = new();
    private readonly Text _notice;
    private readonly Dictionary<Deed, BigAction> _deeds = new();
    private Lumora.Nexus.Cloud.Cdn.MarketStore? _store;

    private readonly Slot _whereCard;
    private readonly Text _whereHead;
    private readonly SocialPicture _world;
    private readonly Slot _worldBox;
    private readonly Text _worldName;
    private readonly Text _worldLine;
    private readonly SocialChip _go;
    private readonly Slot _under;
    private readonly SocialChip _goUnder;
    // too little width, the picture is small and the button goes under the text
    private bool _tight;
    private bool _hasWay;
    private readonly Slot _aboutCard;
    private readonly Text _about;
    private readonly Slot _linkRow;
    private readonly List<(SocialChip Chip, Uri Link)> _links = new();
    private readonly Slot _noteCard;
    private readonly TextInput _note;
    private readonly Slot _groupsCard;
    private readonly Text _groupsHead;
    private readonly Slot _groupRows;
    private readonly List<SocialTieRow> _groups = new();
    private readonly Slot _badgesCard;
    private readonly Text _badgesHead;
    private readonly Slot _badgeRows;
    private readonly List<(Slot Line, SocialBadgeTile Left, SocialBadgeTile Right)> _badges = new();
    private readonly Text _facts;

    private string _id = string.Empty;
    private string _noteFor = string.Empty;
    private ProfileInfo? _profile;
    private bool _failed;
    private int _asks;
    private bool _more;
    // updates left to wait for the layout after More opened, and the column height before it
    private int _reveal;
    private float _before;
    private SocialPlace? _place;
    private string _sentTo = string.Empty;
    private bool _sentWell;
    private float2 _room;
    private bool _stacked;

    private enum Deed
    {
        Add,
        Yes,
        No,
        TakeBack,
        Unblock,
        LetIn,
        NotNow,
        Edit,
        Write,
        Invite,
        Store,
        Pin,
        More,
        KeepTop,
        ClearChat,
        Remove,
        Block,
        Report,
    }

    public string NameShown { get; private set; } = string.Empty;
    public string AccountShown => _id;
    public QuickFace Face => _face;
    public SocialChip Go => _tight ? _goUnder : _go;
    public TextInput NoteField => _note;
    public string NoticeShown => _notice.Slot.ActiveSelf.Value ? _notice.Content.Value : string.Empty;
    public string AboutShown => _aboutCard.ActiveSelf.Value ? _about.Content.Value : string.Empty;
    public BigPane Pane => _pane;
    public Slot? DeedSlot(string name) => Enum.TryParse<Deed>(name, out var deed) && _deeds.TryGetValue(deed, out var action) ? action.Slot : null;

    public SocialPersonPane(BigSocialPage page, Dashboard dash, Slot host, SocialDesk desk, bool rich = false)
    {
        _rich = rich;
        _page = page;
        _dash = dash;
        _desk = desk;
        _pane = new BigPane(host, rich ? DashWindow.GripSize - BigSocialPage.Foot : 0f);
        var left = SettingsUI.Child(_pane.Content, "Who", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -400f), new float2(LeftWidth, 0f));
        var right = SettingsUI.Child(_pane.Content, "What", new float2(0f, 1f), new float2(1f, 1f), new float2(LeftWidth + Gap, -400f), float2.Zero);
        _left = SettingsUI.Rect(left);
        _right = SettingsUI.Rect(right);
        Stack(left, 8f);
        Stack(right, 12f);
        var regular = dash.Font.Target;
        var semibold = dash.FontSemibold.Target ?? regular;
        var bold = dash.FontBold.Target ?? semibold;

        var card = Card(left, "Card", 14f, 7f);
        if (rich)
        {
            var banner = SettingsUI.Child(card, "Banner", new float2(0f, 1f), new float2(1f, 1f),
                new float2(BannerInset, -(BannerInset + BannerTall)), new float2(-BannerInset, -BannerInset));
            banner.AttachComponent<SkipLayout>();
            _banner = new SocialBanner(dash, banner, 9f);
            QuickCentre.Box(card, "BannerRoom", 0f, BannerFree);
        }
        float picture = rich ? BannerPicture : Picture;
        var faceBox = QuickCentre.Box(Centred(card, "FaceRow"), "Face", picture, picture);
        if (rich)
        {
            // has to draw over the banner, the rim cuts the circle out of it
            faceBox.AttachComponent<DrawBatchRoot>();
            var rim = SettingsUI.Fill(faceBox, "Rim", -4f, -4f, -4f, -4f).AttachComponent<RawImage>();
            rim.CornerRadius.Value = picture * 0.5f + 4f;
            rim.Tint.Value = BigPaint.Card;
            rim.HitTarget.Value = false;
        }
        _face = new QuickFace(dash, faceBox, picture, behind: BigPaint.Card);
        _name = QuickCentre.Word(card, "Name", bold, 19f, DashTheme.Text).Shrinks();
        _pronouns = QuickCentre.Word(card, "Pronouns", regular, DashTheme.FontSmall, DashTheme.TextDim).Shrinks();
        _tagRow = Wrapping(card, "Tags", 6f);
        _modeRow = Centred(card, "Mode", 7f);
        _dot = SettingsUI.Panel(QuickCentre.Box(_modeRow, "Dot", 9f, 9f), DashTheme.TextMuted, color.Transparent, 4.5f);
        _mode = QuickCentre.Word(_modeRow, "Word", semibold, DashTheme.FontSmall, DashTheme.Text);
        if (rich)
            _clock = QuickCentre.Word(card, "Clock", regular, 12.5f, DashTheme.TextMuted).Shrinks();
        _said = Wrapped(QuickCentre.Word(card, "Said", regular, DashTheme.FontSmall, DashTheme.Text), TextHorizontalAlignment.Center);

        _notice = Wrapped(QuickCentre.Word(left, "Notice", regular, DashTheme.FontSmall, DashTheme.Warning), TextHorizontalAlignment.Left);
        BuildDeeds(left);

        _whereCard = Card(right, "Where", 14f, 10f);
        _whereHead = Head(_whereCard, semibold);
        var place = QuickCentre.Strip(_whereCard, "Place", 14f);
        _worldBox = QuickCentre.Box(place, "Picture", 150f, 84f);
        _world = new SocialPicture(dash, _worldBox, 10f) { Large = true };
        _worldBox.AttachComponent<Button>().Clicked += (_, _) => { if (_place?.World != null) _page.Frame?.OpenWorld(_place.World); };
        var lines = QuickCentre.Lines(place, "Lines", 4f);
        SocialLay.Wide(lines);
        _worldName = QuickCentre.Word(lines, "Name", bold, 17f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
        _worldLine = Wrapped(QuickCentre.Word(lines, "Line", regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left), TextHorizontalAlignment.Left);
        _under = QuickCentre.Strip(lines, "Under", 0f);
        _goUnder = new SocialChip(dash, _under, "Go", PressGo);
        _under.ActiveSelf.Value = false;
        _go = new SocialChip(dash, place, "Go", PressGo);

        _aboutCard = Card(right, "About", 14f, 8f);
        LocaleTextRegistry.Bind(Head(_aboutCard, semibold), PeopleLocale.SectionAbout);
        _about = Wrapped(QuickCentre.Word(_aboutCard, "Words", regular, 14f, DashTheme.Text, TextHorizontalAlignment.Left), TextHorizontalAlignment.Left);
        _about.LineSpacing.Value = 1.2f;
        _linkRow = QuickCentre.Strip(_aboutCard, "Links", 8f);

        // right under About so what people show off is the next thing read
        _badgesCard = Card(right, "Badges", 14f, 8f);
        _badgesHead = Head(_badgesCard, semibold);
        _badgeRows = Column(_badgesCard, "Rows", 8f);

        _noteCard = Card(right, "Note", 14f, 8f);
        LocaleTextRegistry.Bind(Head(_noteCard, semibold), SocialText.Note);
        var field = QuickCentre.Box(_noteCard, "Field", 0f, 34f);
        field.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        _note = DashTextField.Attach(field, regular, DashTheme.FontSmall, string.Empty, SocialLimits.NoteMax);
        LocaleTextRegistry.Bind(_note.Placeholder, SocialText.NoteHint);
        _note.SubmitOnBlur.Value = true;
        // remember who the note was typed for, otherwise it lands on the next person opened
        _note.EditingStarted += _ => _noteFor = _id;
        _note.EditingFinished += (_, text) => KeepNote(_noteFor, text);

        _groupsCard = Card(right, "Groups", 14f, 8f);
        _groupsHead = Head(_groupsCard, semibold);
        _groupRows = Column(_groupsCard, "Rows", 6f);
        if (rich)
        {
            _ageCard = Card(right, "Age", 14f, 8f);
            LocaleTextRegistry.Bind(Head(_ageCard, semibold), PeopleLocale.SectionAge);
            _age = Wrapped(QuickCentre.Word(_ageCard, "Words", regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left), TextHorizontalAlignment.Left);
        }
        var details = Card(right, "Details", 14f, 8f);
        LocaleTextRegistry.Bind(Head(details, semibold), PeopleLocale.SectionDetails);
        _facts = Wrapped(QuickCentre.Word(details, "Facts", regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left), TextHorizontalAlignment.Left);
        _facts.LineSpacing.Value = 1.35f;
        _facts.RichText.Value = true;
    }

    private static void Stack(Slot slot, float spacing, float pad = 0f)
    {
        var column = slot.AttachComponent<VerticalLayout>();
        column.Spacing.Value = spacing;
        column.PaddingLeft.Value = pad;
        column.PaddingRight.Value = pad;
        column.PaddingTop.Value = pad;
        column.PaddingBottom.Value = pad;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        column.MainAlignment.Value = MainAxisAlignment.Start;
    }

    private static Slot Column(Slot parent, string name, float spacing, float pad = 0f)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        Stack(slot, spacing, pad);
        return slot;
    }

    private static Slot Card(Slot parent, string name, float pad, float spacing)
    {
        var slot = Column(parent, name, spacing, pad);
        slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        return slot;
    }

    private static Slot Centred(Slot parent, string name, float spacing = 0f) => QuickCentre.Strip(parent, name, spacing, MainAxisAlignment.Center);

    // a plain row squeezes every chip till the words are dots once there are a few, wrapping keeps each one whole
    private static Slot Wrapping(Slot parent, string name, float spacing)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var wrap = slot.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = spacing;
        wrap.LineSpacing.Value = spacing;
        wrap.RowJustify.Value = MainAxisAlignment.Center;
        return slot;
    }

    private static Text Head(Slot card, IAssetProvider<FontSet>? font)
        => QuickCentre.Word(card, "Head", font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();

    private static Text Wrapped(Text text, TextHorizontalAlignment align)
    {
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    private void BuildDeeds(Slot left)
    {
        var friends = ActionColour.Of(ActionColour.Friends);
        var quiet = DashTheme.TextDim;
        Add(Deed.Add, "friends", PeopleLocale.AddFriend, friends, BigAction.Look.Main, () => Press(SocialAct.Add));
        Add(Deed.Yes, "check", SocialText.SayYes, friends, BigAction.Look.Main, () => Press(SocialAct.Accept));
        Add(Deed.No, "close", SocialText.SayNo, quiet, BigAction.Look.Plain, () => Press(SocialAct.Decline));
        Add(Deed.TakeBack, "undo", PeopleLocale.CancelRequest, quiet, BigAction.Look.Plain, () => Press(SocialAct.Cancel));
        Add(Deed.Unblock, "lock", PeopleLocale.Unblock, ActionColour.Of(ActionColour.Unblock), BigAction.Look.Main, () => Press(SocialAct.Unblock));
        Add(Deed.LetIn, "leave", JoinAskLocale.LetIn, ActionColour.Of(ActionColour.Join), BigAction.Look.Main, () => Answer(true));
        Add(Deed.NotNow, "close", JoinAskLocale.NotNow, quiet, BigAction.Look.Plain, () => Answer(false));
        Add(Deed.Edit, "pencil", PeopleLocale.EditProfile, ActionColour.Of(ActionColour.Profile), BigAction.Look.Plain, () => QuickActions.Open<ProfileScreen>(_dash));
        Add(Deed.Write, "chat", SocialText.Write, ActionColour.Of(ActionColour.Messages), BigAction.Look.Plain, () => _page.Frame?.OpenChat(_id));
        Add(Deed.Invite, "plus", SocialText.Invite, ActionColour.Of(ActionColour.Invite), BigAction.Look.Plain, Invite);
        Add(Deed.Store, "market", Market.MarketStoreLookup.StoreWord, ActionColour.Of(ActionColour.Market), BigAction.Look.Plain, OpenStore);
        // a main button in the window, in the small menu it sits under More
        if (_rich)
            AddTop();
        Add(Deed.Pin, "pin", SocialText.PinOn, ActionColour.Of(ActionColour.Workspace), BigAction.Look.Plain, TogglePin);
        Add(Deed.More, "more", SocialText.More, quiet, BigAction.Look.Plain, ToggleMore);
        if (!_rich)
            AddTop();
        Add(Deed.ClearChat, "trash", PeopleLocale.ClearChat, quiet, BigAction.Look.Plain, ClearChat);
        Add(Deed.Report, "alert", SocialText.Report, ActionColour.Of(ActionColour.Report), BigAction.Look.Plain, () => _page.Borrow(PeopleScreen.Part.Report));
        Add(Deed.Remove, "minus", PeopleLocale.RemoveFriend, quiet, BigAction.Look.Danger, Remove);
        Add(Deed.Block, "lock", PeopleLocale.Block, quiet, BigAction.Look.Danger, () => _desk.Block(_id, NameShown));

        void AddTop() => Add(Deed.KeepTop, "star", SocialText.KeepTop, ActionColour.Of(ActionColour.Camera), BigAction.Look.Plain, ToggleTop);

        void Add(Deed deed, string icon, in LocaleText word, in color hue, BigAction.Look look, Action press)
        {
            var slot = QuickCentre.Box(left, deed.ToString(), 0f, BigAction.Height);
            slot.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
            _deeds[deed] = new BigAction(_dash, slot, icon, word, hue, look, press);
        }
    }

    public void Show(string accountId, bool top)
    {
        if (top)
            _pane.ToTop();
        bool other = accountId != _id;
        if (other)
        {
            if (_note.IsFocused)
                _note.Unfocus();
            _id = accountId;
            _profile = null;
            _store = null;
            _failed = false;
            _more = false;
            _sentTo = string.Empty;
        }
        Stale();
        Draw();
    }

    // reloads, whats shown stays until the new data is in
    public void Stale()
    {
        var social = Engine.Current?.Social;
        if (social != null && _id.Length > 0)
            Read(social, _id);
        if (_id.Length > 0)
            ReadStore(_id);
    }

    private async void ReadStore(string id)
    {
        var store = await Market.MarketStoreLookup.OfAsync(id);
        _page.World?.RunInUpdates(0, () =>
        {
            if (_page.IsDestroyed || id != _id || ReferenceEquals(store, _store))
                return;
            _store = store;
            _page.Redraw();
        });
    }

    // your own goes to My store, anyone else's to the store page
    private void OpenStore()
    {
        var store = _store;
        if (store == null)
            return;
        bool self = store.OwnerId == Engine.Current?.Social?.SelfId;
        MarketScreen.InDash(market =>
        {
            if (self)
                market.OpenMine();
            else
                market.OpenStore(store.Id);
        });
    }

    private async void Read(ISocialService social, string id)
    {
        int ask = ++_asks;
        ApiResponse<ProfileInfo>? answer = null;
        try
        {
            answer = await social.GetProfileAsync(id);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"SocialPersonPane: reading a profile failed - {ex.Message}");
        }
        _page.World?.RunInUpdates(0, () =>
        {
            if (_page.IsDestroyed || ask != _asks || id != _id)
                return;
            _failed = answer is not { Success: true, Data: not null };
            if (!_failed)
                _profile = answer!.Data;
            _page.Redraw();
        });
    }

    private ProfileInfo? Known(ISocialService? social)
    {
        if (_profile != null || social == null)
            return _profile;
        if (social.FindFriend(_id) is { } friend)
        {
            return new ProfileInfo
            {
                Id = _id,
                Username = friend.Username,
                NameColor = friend.NameColor,
                AvatarHash = friend.AvatarHash,
                AnimatedPictures = friend.AnimatedPictures,
                StatusText = friend.StatusText,
                AccountKind = friend.AccountKind,
                Note = friend.Note,
            };
        }
        foreach (var request in social.Requests)
        {
            if (request.OtherId == _id)
                return new ProfileInfo { Id = _id, Username = request.OtherName, NameColor = request.NameColor, AvatarHash = request.AvatarHash, AnimatedPictures = request.AnimatedPictures };
        }
        foreach (var block in social.Blocks)
        {
            if (block.UserId == _id)
                return new ProfileInfo { Id = _id, Username = block.Username, NameColor = block.NameColor, AvatarHash = block.AvatarHash };
        }
        return null;
    }

    private static FriendRequestInfo? RequestWith(ISocialService? social, string id)
    {
        if (social == null)
            return null;
        foreach (var request in social.Requests)
        {
            if (request.OtherId == id)
                return request;
        }
        return null;
    }

    public void Draw()
    {
        var social = Engine.Current?.Social;
        var known = Known(social);
        var friend = social?.FindFriend(_id);
        bool self = social?.SelfId == _id;
        NameShown = known?.Username is { Length: > 0 } name ? name : _failed ? PeopleLocale.LoadFailed.Resolve() : "...";
        string? mode = self ? social!.OwnStatusMode ?? StatusModes.Online : friend != null ? friend.Presence?.Mode ?? StatusModes.Offline : null;

        _face.Bind(_id, known?.Username ?? string.Empty, self ? social!.OwnAvatarHash ?? known?.AvatarHash : known?.AvatarHash, known?.AnimatedPictures == true, mode);
        ListingStyle.SetText(_name, NameShown);
        ListingStyle.SetTextColor(_name, PeopleFormat.NameColor(known?.NameColor));
        Say(_pronouns, known?.Pronouns);
        ListingStyle.SetActive(_modeRow, mode != null);
        if (mode != null)
        {
            SettingsUI.SetFill(_dot, PeopleFormat.StatusColor(mode));
            ListingStyle.SetText(_mode, (friend != null && _page.Writes(_id) ? PeopleLocale.ChatTyping.Resolve() : PeopleFormat.StatusLabel(mode)));
        }
        Say(_said, known?.StatusText);
        if (_rich)
        {
            _banner!.Bind(known?.BannerHash, PeopleFormat.NameColor(known?.NameColor), known?.AnimatedPictures == true);
            Say(_clock!, !self && PeopleFormat.TheirTime(known?.TimeZone) is { } clock ? PeopleLocale.TheirTime(clock).Resolve() : null);
            ListingStyle.SetActive(_ageCard!, self);
            ListingStyle.SetText(_age!, (known?.AgeVerified == true ? PeopleLocale.AgeOn : PeopleLocale.AgeUnavailable).Resolve());
        }
        DrawTags(known, friend != null);
        DrawNotice();
        DrawDeeds(social, friend, self);
        DrawWhere(social, friend, self);
        DrawAbout(known);
        DrawNote(known, self);
        DrawTies(known);
        DrawFacts(known, friend);
        Measure();
    }

    private static void Say(Text text, string? words)
    {
        words = words?.Trim() ?? string.Empty;
        ListingStyle.SetText(text, words);
        ListingStyle.SetActive(text.Slot, words.Length > 0);
    }

    private void DrawTags(ProfileInfo? known, bool friend)
    {
        var tags = new List<(string Word, color Tint)>();
        if (known != null)
        {
            if (AccountKinds.IsBot(known.AccountKind))
                tags.Add((PeopleLocale.ChipBot.Resolve(), PeopleFormat.BotTint));
            if (known.IsStaff)
                tags.Add((PeopleLocale.ChipStaff.Resolve(), DashTheme.Accent));
            if (known.IsModerator)
                tags.Add((PeopleLocale.ChipModerator.Resolve(), DashTheme.Positive));
            foreach (var title in Nexus.Cloud.Cdn.StaffTitles.Split(Nexus.Cloud.Cdn.StaffTitles.Join(known.Titles, known.IsQa)))
                tags.Add((Avatar.StaffTitleLook.Name(title).Resolve(), Avatar.StaffTitleLook.Of(title).Rim));
            if (known.AgeVerified)
                tags.Add((PeopleLocale.ChipAdult.Resolve(), DashTheme.Warning));
            if (!string.IsNullOrEmpty(known.SupporterTier))
                tags.Add((known.SupporterTier!, PeopleFormat.ParseColor(known.SupporterColor, DashTheme.Warning)));
        }
        if (_rich && friend)
            tags.Add((PeopleLocale.Friend.Resolve(), ActionColour.Of(ActionColour.Friends)));
        ListingStyle.SetActive(_tagRow, tags.Count > 0);
        for (int i = 0; i < System.Math.Max(tags.Count, _tags.Count); i++)
        {
            if (i >= _tags.Count)
                _tags.Add(MakeTag(i));
            var (slot, plate, word) = _tags[i];
            ListingStyle.SetActive(slot, i < tags.Count);
            if (i >= tags.Count)
                continue;
            ListingStyle.SetText(word, tags[i].Word);
            ListingStyle.SetTextColor(word, BigPaint.Mix(DashTheme.Text, tags[i].Tint, 0.6f));
            SettingsUI.SetPaint(plate, BigPaint.Soft(tags[i].Tint), color.Transparent);
        }
    }

    private (Slot, RoundedPanel, Text) MakeTag(int index)
    {
        var slot = _tagRow.AddSlot("Tag" + index);
        slot.AttachComponent<RectTransform>();
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, color.Transparent, DashTheme.RadiusChip);
        var lay = slot.AttachComponent<HorizontalLayout>();
        lay.PaddingLeft.Value = 8f;
        lay.PaddingRight.Value = 8f;
        lay.StretchWidth.Value = false;
        lay.StretchHeight.Value = false;
        lay.CrossAlignment.Value = LayoutAlignment.Center;
        SocialLay.Tall(slot, 20f);
        return (slot, plate, QuickCentre.Word(slot, "Word", _dash.FontSemibold.Target ?? _dash.Font.Target, DashTheme.FontLabel, DashTheme.Text));
    }

    private void DrawNotice()
    {
        bool refused = _desk.Refused.TryGetValue(_id, out var why);
        bool sent = _sentTo.Length > 0;
        string words = refused ? why! : sent ? _sentTo : _failed && _profile == null ? PeopleLocale.LoadFailed.Resolve() : string.Empty;
        Say(_notice, words);
        ListingStyle.SetTextColor(_notice, !refused && sent && _sentWell ? DashTheme.Positive : DashTheme.Warning);
    }

    private void DrawDeeds(ISocialService? social, FriendInfo? friend, bool self)
    {
        bool blocked = social?.IsBlocked(_id) == true;
        var request = RequestWith(social, _id);
        var ask = JoinAskDesk.Current.FromFriend(_id);
        bool stranger = !self && friend == null && !blocked;
        Offer(Deed.Add, stranger && request == null);
        Offer(Deed.Yes, stranger && request is { Incoming: true });
        Offer(Deed.No, stranger && request is { Incoming: true });
        Offer(Deed.TakeBack, stranger && request is { Incoming: false });
        Offer(Deed.Unblock, blocked);
        Offer(Deed.LetIn, ask is { Working: false });
        Offer(Deed.NotNow, ask is { Working: false });
        if (ask != null)
            _deeds[Deed.LetIn].Set(ask.PassesOn ? JoinAskLocale.AskHost : JoinAskLocale.LetIn);
        Offer(Deed.Edit, self);
        Offer(Deed.Write, friend != null);
        Offer(Deed.Invite, friend != null);
        Offer(Deed.Store, _store != null);
        if (friend != null)
            DrawInvite();
        bool pinned = QuickPins.Has(QuickPins.Kind.Friend, _id);
        Offer(Deed.Pin, friend != null && !_rich);
        _deeds[Deed.Pin].Set(pinned ? SocialText.PinOff : SocialText.PinOn);
        bool others = !self && social != null;
        Offer(Deed.More, others);
        _deeds[Deed.More].Set(_more ? SocialText.Less : SocialText.More);
        Offer(Deed.KeepTop, others && (_more || _rich) && friend != null);
        _deeds[Deed.KeepTop].Set(friend?.Pinned == true ? SocialText.LetGo : SocialText.KeepTop);
        Offer(Deed.ClearChat, others && _more && friend != null);
        Offer(Deed.Report, others && _more && Reports.CanReport(_id, social!.SelfId));
        Offer(Deed.Remove, others && _more && friend != null);
        Offer(Deed.Block, others && _more && !blocked);
    }

    private void Offer(Deed deed, bool shown) => ListingStyle.SetActive(_deeds[deed].Slot, shown);

    private void DrawInvite()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        var right = SessionInvites.RightOf(world, world?.LocalUser);
        string why = !right.Allowed ? InviteLocale.Bar(right.Bar).Resolve() : SessionInvites.UserOf(world!, _id) != null ? InviteLocale.PickerHere.Resolve() : string.Empty;
        _deeds[Deed.Invite].SetAvailable(why.Length == 0, why);
        if (_rich)
            _deeds[Deed.Invite].Set(why.Length == 0 ? InviteLocale.InviteTo(WorldManager.DisplayName(world!)) : SocialText.Invite);
    }

    private void DrawWhere(ISocialService? social, FriendInfo? friend, bool self)
    {
        _place = null;
        if (_rich && self && Here is { } mine)
        {
            ListingStyle.SetActive(_whereCard, true);
            LocaleTextRegistry.Bind(_whereHead, PeopleLocale.SectionWhereSelf);
            ListingStyle.SetActive(_worldBox, true);
            ListingStyle.SetActive(_worldName.Slot, true);
            string called = WorldManager.DisplayName(mine);
            _world.Bind(new QuickWorldEntry { Key = "own", Name = called, PictureInline = mine.PreviewThumbnailBase64 }, called, "worlds");
            ListingStyle.SetText(_worldName, called);
            ListingStyle.SetText(_worldLine, PeopleLocale.PrivacyHint.Resolve());
            OfferGo(null);
            return;
        }
        if (social == null || friend == null)
        {
            bool stranger = !self && social?.SelfId != null && !social.IsBlocked(_id);
            ListingStyle.SetActive(_whereCard, stranger);
            if (stranger)
            {
                LocaleTextRegistry.Bind(_whereHead, SocialText.WhereNow(NameShown));
                ListingStyle.SetActive(_worldBox, false);
                ListingStyle.SetActive(_worldName.Slot, false);
                ListingStyle.SetText(_worldLine, SocialText.NotFriends.Resolve());
                OfferGo(null);
            }
            return;
        }
        ListingStyle.SetActive(_whereCard, true);
        LocaleTextRegistry.Bind(_whereHead, SocialText.WhereNow(friend.Username));
        ListingStyle.SetActive(_worldName.Slot, true);
        if (!FriendJoinAccess.HasLocation(friend.Presence))
        {
            ListingStyle.SetActive(_worldBox, false);
            bool hidden = friend.Presence is { IsOnline: true, IsPrivate: true };
            ListingStyle.SetText(_worldName, hidden ? PeopleLocale.PrivateWorld.Resolve()
                : friend.Presence?.IsOnline == true ? SocialText.Nowhere.Resolve() : PeopleLocale.OfflineNow.Resolve());
            ListingStyle.SetText(_worldLine, hidden ? SocialText.HiddenLine.Resolve() : friend.Presence?.IsOnline == true ? SocialText.NowhereLine.Resolve()
                : friend.Presence?.LastSeen is DateTime seen ? SocialText.LastSeen(PeopleFormat.Ago(seen)).Resolve() : string.Empty);
            OfferGo(null);
            return;
        }
        foreach (var place in SocialPlaces.Read(social, _desk.Refused))
        {
            if (place.Friends.Contains(friend))
                _place = place;
        }
        if (_place == null)
            return;
        ListingStyle.SetActive(_worldBox, true);
        _world.Bind(_place.World, _place.Name, "worlds");
        ListingStyle.SetText(_worldName, _place.Name);
        string line = _place.Line;
        FriendInfo? also = null;
        int more = -1;
        foreach (var other in _place.Friends)
        {
            if (other.UserId == _id)
                continue;
            also ??= other;
            more++;
        }
        if (also != null)
            line = SocialText.Pair(line, (more > 0 ? SocialText.AlsoMany(also.Username, more) : SocialText.AlsoOne(also.Username)).Resolve()).Resolve();
        ListingStyle.SetText(_worldLine, line);
        // the friends own door and not the groups, an ask goes to the friend on show
        OfferGo(SocialPlaces.DeedOf(friend, FriendJoinAccess.DoorOf(friend.UserId, friend.Presence), _place.Session));
    }

    private static World? Here
        => Engine.Current?.WorldManager?.FocusedWorld is { IsDestroyed: false, IsUserspace: false } world ? world : null;

    private void DrawAbout(ProfileInfo? known)
    {
        var render = string.IsNullOrWhiteSpace(known?.Bio) ? BioRender.Empty : BioMarkdown.Render(known!.Bio, PeopleFormat.BioInks);
        bool any = !string.IsNullOrWhiteSpace(render.Plain);
        ListingStyle.SetActive(_aboutCard, _profile != null || any);
        if (_about.RichText.Value != any)
            _about.RichText.Value = any;
        ListingStyle.SetText(_about, any ? render.Rich : PeopleLocale.NoBio.Resolve());
        ListingStyle.SetTextColor(_about, any ? DashTheme.Text : DashTheme.TextMuted);
        ListingStyle.SetActive(_linkRow, render.Links.Count > 0);
        for (int i = 0; i < System.Math.Max(render.Links.Count, _links.Count); i++)
        {
            bool on = i < render.Links.Count;
            if (i >= _links.Count)
            {
                int index = i;
                _links.Add((new SocialChip(_dash, _linkRow, "Link" + i, _ => OpenLink(_links[index].Link)), render.Links[i]));
            }
            _links[i].Chip.Show(on);
            if (!on)
                continue;
            _links[i] = (_links[i].Chip, render.Links[i]);
            string host = render.Links[i].Host;
            _links[i].Chip.Set(new SocialDeed(SocialAct.Open, host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host, ActionColour.Of(ActionColour.Worlds), true, BioMarkdown.Display(render.Links[i])));
        }
    }

    private void OpenLink(Uri link)
    {
        if (Uri.TryCreate(BioMarkdown.Display(link), UriKind.Absolute, out var address))
            Lumora.Core.Components.Utility.WebLink.AskToOpen(address, PeopleLocale.LinkReason(NameShown).Resolve());
    }

    private void DrawNote(ProfileInfo? known, bool self)
    {
        bool shown = !self && Engine.Current?.Social is { SelfId: not null } social && !social.IsBlocked(_id);
        ListingStyle.SetActive(_noteCard, shown);
        if (!shown || _note.IsFocused)
            return;
        string note = known?.Note ?? Engine.Current?.Social?.FindFriend(_id)?.Note ?? string.Empty;
        if (_note.Text.Value != note)
            _note.Text.Value = note;
    }

    private void KeepNote(string person, string? text)
    {
        if (person.Length == 0)
            return;
        string words = (text ?? string.Empty).Trim();
        string before = (person == _id ? _profile?.Note : null) ?? Engine.Current?.Social?.FindFriend(person)?.Note ?? string.Empty;
        if (words == before.Trim())
            return;
        if (person == _id && _profile != null)
            _profile = _profile with { Note = words };
        _desk.Run(person, s => s.SetNoteAsync(person, words.Length == 0 ? null : words));
    }

    private void DrawTies(ProfileInfo? known)
    {
        var groups = new List<ProfileGroupInfo>();
        foreach (var group in known?.Groups ?? new List<ProfileGroupInfo>())
            groups.Insert(group.Represented ? 0 : groups.Count, group);
        ListingStyle.SetActive(_groupsCard, groups.Count > 0);
        LocaleTextRegistry.Bind(_groupsHead, PeopleLocale.SectionCount(PeopleLocale.SectionGroups, groups.Count));
        for (int i = 0; i < System.Math.Max(groups.Count, _groups.Count); i++)
        {
            if (i >= _groups.Count)
                _groups.Add(new SocialTieRow(_dash, _groupRows, "Group" + i));
            _groups[i].Show(i < groups.Count);
            if (i >= groups.Count)
                continue;
            var group = groups[i];
            string role = group.Role.Length > 0 ? group.Tag.Length > 0 ? group.Tag + ", " + group.Role : group.Role : group.Tag;
            if (_rich && group.Represented)
                role = role.Length > 0 ? SocialText.Pair(role, PeopleLocale.Represented.Resolve()).Resolve() : PeopleLocale.Represented.Resolve();
            _groups[i].Bind(group.Id, group.Name, role, group.IconHash, () =>
                QuickActions.Open<GroupsScreen>(_dash, screen => screen.ShowGroup(group.Id)), hue: group.Color);
        }
        DrawBadges(known);
    }

    // From Lumora ones first, then the three the person picked. an older service only sends its granted list
    private static List<ProfileBadgeInfo> BadgesOf(ProfileInfo? known)
    {
        var badges = new List<ProfileBadgeInfo>();
        if (known == null)
            return badges;
        if (known.ShownBadges.Count > 0)
        {
            badges.AddRange(known.ShownBadges);
            return badges;
        }
        foreach (var granted in known.Badges)
        {
            badges.Add(new ProfileBadgeInfo
            {
                Key = ProfileBadgeKinds.AwardPrefix + granted.Key,
                Name = granted.Name,
                Description = granted.Description,
                Color = granted.Color,
                IconHash = granted.IconHash,
                Since = granted.GrantedAt,
            });
        }
        return badges;
    }

    // two to a line in a wide window, one under the other otherwise
    private void DrawBadges(ProfileInfo? known)
    {
        var badges = BadgesOf(known);
        ListingStyle.SetActive(_badgesCard, badges.Count > 0);
        LocaleTextRegistry.Bind(_badgesHead, PeopleLocale.SectionCount(PeopleLocale.SectionBadges, badges.Count));
        int columns = _rich && !_stacked ? 2 : 1;
        int lines = (badges.Count + columns - 1) / columns;
        while (_badges.Count < lines)
        {
            var line = _badgeRows.AddSlot("Line" + _badges.Count);
            line.AttachComponent<RectTransform>();
            var lay = line.AttachComponent<HorizontalLayout>();
            lay.Spacing.Value = 8f;
            lay.StretchWidth.Value = true;
            lay.StretchHeight.Value = false;
            _badges.Add((line, new SocialBadgeTile(_dash, line, "Left"), new SocialBadgeTile(_dash, line, "Right")));
        }
        for (int i = 0; i < _badges.Count; i++)
        {
            var (line, left, right) = _badges[i];
            ListingStyle.SetActive(line, i < lines);
            if (i >= lines)
                continue;
            left.Bind(badges[i * columns]);
            if (columns == 1)
                right.Show(false);
            else if (i * 2 + 1 < badges.Count)
                right.Bind(badges[i * 2 + 1]);
            else
                right.Blank();
        }
    }

    private void DrawFacts(ProfileInfo? known, FriendInfo? friend)
    {
        var facts = new List<string>();
        void Fact(LocaleText what, string? value)
        {
            if (!string.IsNullOrEmpty(value))
                facts.Add(PeopleFormat.EscapeRich(what.Resolve()) + "   <color=#F2F1F8>" + PeopleFormat.EscapeRich(value!) + "</color>");
        }
        if (_profile != null)
        {
            Fact(PeopleLocale.FactLanguages, known!.Languages.Count > 0 ? PeopleFormat.LanguageNames(known.Languages) : null);
            string? clock = PeopleFormat.TheirTime(known.TimeZone);
            Fact(PeopleLocale.FactTimeZone, clock == null ? known.TimeZone : known.TimeZone + "  (" + clock + ")");
            Fact(PeopleLocale.FactMemberSince, known.RegistrationDate > DateTime.MinValue.AddDays(1) ? PeopleFormat.MonthYear(known.RegistrationDate) : null);
        }
        Fact(PeopleLocale.FactFriendsSince, friend != null && friend.Since > DateTime.MinValue.AddDays(1) ? PeopleFormat.MonthYear(friend.Since) : null);
        ListingStyle.SetText(_facts, string.Join("\n", facts));
        ListingStyle.SetActive(_facts.Slot.Parent, facts.Count > 0);
    }

    private SocialEntry Entry()
    {
        var social = Engine.Current?.Social;
        return new SocialEntry { Key = _id, AccountId = _id, Name = NameShown, Ref = RequestWith(social, _id)?.Id ?? string.Empty };
    }

    private void Press(SocialAct act)
    {
        _sentTo = string.Empty;
        _page.Press(Entry(), act);
    }

    private void PressGo(SocialAct act)
    {
        if (_place?.Deed == null)
            return;
        _page.GoingTo(Engine.Current?.Social?.FindFriend(_id)?.Presence?.SessionId);
        if (act == SocialAct.WaitPlace)
            _desk.WaitPlace(_id, _place.Session);
        else
            _desk.Join(_id);
    }

    private void Answer(bool letIn)
    {
        if (JoinAskDesk.Current.FromFriend(_id) is not { } ask || !(letIn ? JoinAskDesk.Current.LetIn(ask.Key) : JoinAskDesk.Current.NotNow(ask.Key)))
            _desk.Refuse(_id, JoinAskLocale.OverText.Resolve());
        _page.Redraw();
    }

    private async void Invite()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        string person = _id;
        string name = NameShown;
        if (world == null)
            return;
        _desk.Refused.Remove(person);
        (_sentTo, _sentWell) = (InviteLocale.Sending.Resolve(), true);
        _page.Redraw();
        InviteOutcome? outcome = null;
        string? why = null;
        try
        {
            var sent = await InviteSender.SendAsync(world, new[] { person });
            outcome = sent.Count > 0 ? sent[0] : null;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"SocialPersonPane: an invite failed - {ex.Message}");
            why = PeopleLocale.ActionFailed.Resolve();
        }
        _page.World?.RunInUpdates(0, () =>
        {
            if (_page.IsDestroyed || person != _id)
                return;
            _sentWell = outcome is { Sent: true };
            _sentTo = _sentWell ? InviteLocale.SentTo(name).Resolve()
                : InviteLocale.Failed(name, why ?? (outcome != null ? PeopleScreen.Why(outcome) : PeopleLocale.ActionFailed.Resolve())).Resolve();
            _page.Redraw();
        });
    }

    private void ToggleMore()
    {
        _more = !_more;
        _reveal = _more ? 30 : 0;
        _before = HeightOf(_left);
        _page.Redraw();
    }

    private void TogglePin()
    {
        if (QuickPins.Has(QuickPins.Kind.Friend, _id))
            QuickPins.Remove(QuickPins.Kind.Friend, _id);
        else if (!QuickPins.Add(QuickPins.Kind.Friend, _id, NameShown, Engine.Current?.Social?.FindFriend(_id)?.AvatarHash))
            _desk.Refuse(_id, QuickEditLocale.Full.Resolve());
        _page.Redraw();
    }

    private void ToggleTop()
    {
        string person = _id;
        bool pinned = Engine.Current?.Social?.FindFriend(person)?.Pinned == true;
        _desk.Run(person, s => s.SetPinnedAsync(person, !pinned));
    }

    private void ClearChat()
    {
        string person = _id;
        ModalHost.Confirm(_page.Slot, PeopleLocale.ClearTitle(NameShown), PeopleLocale.ClearMessage, PeopleLocale.ClearChat,
            () => _desk.Run(person, s => s.ClearChatAsync(person), () => PeopleScreen.Forget(_dash, person)));
    }

    private void Remove()
    {
        string person = _id;
        ModalHost.Confirm(_page.Slot, PeopleLocale.RemoveTitle(NameShown), PeopleLocale.RemoveMessage, PeopleLocale.RemoveFriend,
            () => _desk.Run(person, s => s.RemoveFriendAsync(person), Stale));
    }

    private void OfferGo(SocialDeed? deed)
    {
        _hasWay = deed != null;
        if (deed is { } way)
        {
            _go.Set(way);
            _goUnder.Set(way);
        }
        ShowGo();
    }

    private void ShowGo()
    {
        _go.Show(_hasWay && !_tight);
        ListingStyle.SetActive(_under, _hasWay && _tight);
    }

    private void Tighten(bool tight)
    {
        if (tight == _tight)
            return;
        _tight = tight;
        var size = _worldBox.GetComponent<LayoutElement>()!;
        size.MinWidth.Value = size.PreferredWidth.Value = tight ? 76f : 150f;
        size.MinHeight.Value = size.PreferredHeight.Value = tight ? 48f : 84f;
        ShowGo();
    }

    public void Layout(float width, float height)
    {
        _room = new float2(width, height);
        _stacked = width < StackUnder;
        Measure();
    }

    public void Step()
    {
        Measure();
        if (_reveal == 0)
            return;
        _reveal--;
        float tall = HeightOf(_left);
        if (tall <= _before + 1f)
            return;
        // what More opened sits under the fold, scroll to it
        _reveal = 0;
        _pane.Scroll.AbsolutePosition = new float2(0f, MathF.Max(_pane.Scroll.AbsolutePosition.y, MathF.Min(tall, _pane.ContentHeight) - _room.y));
    }

    private void Measure()
    {
        if (_room.x <= 1f)
            return;
        float left = HeightOf(_left);
        float right = HeightOf(_right);
        float content = _stacked ? left + Gap + right : MathF.Max(left, right);
        float width = _room.x;
        float wide = MathF.Min(LeftWidth, width * 0.42f);
        Tighten((_stacked ? width : width - wide - Gap) < TightUnder);
        if (_stacked)
        {
            SettingsUI.SetAnchors(_left, new float2(0f, 1f), new float2(1f, 1f));
            SettingsUI.SetOffsets(_left, new float2(0f, -left), float2.Zero);
            SettingsUI.SetOffsets(_right, new float2(0f, -(left + Gap + right)), new float2(0f, -(left + Gap)));
        }
        else
        {
            SettingsUI.SetAnchors(_left, new float2(0f, 1f), new float2(0f, 1f));
            SettingsUI.SetOffsets(_left, new float2(0f, -left), new float2(wide, 0f));
            SettingsUI.SetOffsets(_right, new float2(wide + Gap, -right), float2.Zero);
        }
        _pane.SetHeight(content, _room.y);
    }

    private static float HeightOf(RectTransform column)
    {
        float top = column.ArrangedRect.yMax;
        float bottom = top;
        foreach (var child in column.Slot.Children)
        {
            if (child.ActiveSelf.Value && child.GetComponent<RectTransform>() is { } rect && rect.ArrangedRect.height < 5000f)
                bottom = MathF.Min(bottom, rect.ArrangedRect.yMin);
        }
        return MathF.Ceiling(top - bottom);
    }
}
