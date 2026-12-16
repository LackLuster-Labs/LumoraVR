// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Network;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class PeopleScreen
{
    private const int TagCount = 5;
    private const float TagHeight = 18f;
    private const float ModeHeight = 16f;
    private const float ModeSpill = 10f;
    private const float BubbleTop = 8f;
    private const float BubbleHeight = 22f;
    private const float BubbleLeft = 10f;
    private const float RowGap = 12f;

    private PaneView _pane = PaneView.Empty;
    private string _personId = string.Empty;
    private PersonTab _tab = PersonTab.Profile;
    private ProfileInfo? _profile;
    private LoadState _profileLoad = LoadState.Idle;
    private string? _paneError;
    private string? _paneNotice;
    private readonly Dictionary<string, ProfileInfo> _profiles = new(StringComparer.Ordinal);

    private Slot? _personHeader;
    private Slot? _titleHeader;
    private Slot? _bodyArea;
    private ListingView? _body;
    private DashScrollbar? _bodyBar;
    private readonly ListingItemSource _bodyItems = new();
    private float _headerHeight;

    private PeopleBanner? _banner;
    private Slot? _faceHost;
    private PeopleAvatar? _face;
    private Text? _name;
    private RectTransform? _nameRect;
    private readonly PeopleTag[] _tags = new PeopleTag[TagCount];
    private Text? _languagesText;
    private Slot? _bubble;
    private RectTransform? _bubbleRect;
    private Text? _bubbleText;
    private Text? _modeText;
    private Slot? _actions;
    private SettingsChip? _save;
    private SettingsChip? _cancel;
    private Slot? _rule;

    private Text? _titleText;
    private Text? _titleSub;
    private Slot? _titleBack;
    private RectTransform? _titleTextRect;
    private RectTransform? _titleSubRect;

    private void BuildPersonPane(Slot pane)
    {
        _bodyArea = SettingsUI.Fill(pane, "Body");
        var viewport = SettingsUI.Fill(_bodyArea, "Viewport", 0f, 0f, BarRoom, 0f);
        _body = ListingView.Attach(viewport, HouseStyle(), Templates(), _bodyItems);
        _bodyBar = DashScrollbar.OnRightEdge(_bodyArea, 0f, 0f, 0f, 0.5f);
        _bodyBar.Bind(_body.Scroll, SettingsUI.Rect(viewport), _body.ContentSlot == null ? null : SettingsUI.Rect(_body.ContentSlot), MarkDirty);
        if (_body.Scroll != null)
            _chatFollow = new ScrollFollow(_body.Scroll);

        BuildCompose(pane);
        BuildPersonHeader(pane);
        BuildTitleHeader(pane);
    }

    // face and buttons sit on separate chunks so they always draw over the banner picture
    private void BuildPersonHeader(Slot pane)
    {
        var header = SettingsUI.Fill(pane, "PersonHeader");
        header.AttachComponent<DrawBatchRoot>();
        _personHeader = header;

        var bannerHost = SettingsUI.Child(header, "Banner", new float2(0f, 1f), new float2(1f, 1f),
            new float2(0f, -PeopleMetrics.BannerHeight), float2.Zero);
        _banner = PeopleBanner.Build(bannerHost, DashTheme.RadiusCard, round: false);

        _faceHost = SettingsUI.Child(header, "Face", new float2(0f, 1f), new float2(0f, 1f),
            new float2(PeopleMetrics.FaceLeft, -(PeopleMetrics.FaceTop + PeopleMetrics.FaceSize)),
            new float2(PeopleMetrics.FaceLeft + PeopleMetrics.FaceSize, -PeopleMetrics.FaceTop));
        _faceHost.AttachComponent<DrawBatchRoot>();
        _face = PeopleAvatar.Build(_faceHost, _fonts.Strong, PeopleMetrics.FaceSize, PeopleMetrics.FaceRing, 0f, DashTheme.FontDisplay);
        BuildBubble(header);

        // official status under the picture, where the report button used to leave a gap (issue 382)
        float faceBottom = PeopleMetrics.FaceTop + PeopleMetrics.FaceSize;
        _modeText = SettingsUI.Label(header, "Mode", _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(0f, 1f), new float2(PeopleMetrics.FaceLeft - ModeSpill, -(faceBottom + 2f + ModeHeight)),
            new float2(PeopleMetrics.FaceLeft + PeopleMetrics.FaceSize + ModeSpill, -(faceBottom + 2f)), shrinkToFit: true);

        _name = SettingsUI.Label(header, "Name", _fonts.Strong, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(PeopleMetrics.NameLeft, -104f), new float2(-150f, -80f), shrinkToFit: true);
        _nameRect = SettingsUI.Rect(_name.Slot);
        // rich for the pronouns after the name, PeopleFormat.NameWithPronouns escapes both
        _name.RichText.Value = true;
        for (int i = 0; i < TagCount; i++)
            _tags[i] = PeopleTag.Build(header, "Tag" + i, _fonts.Medium, TagHeight);

        _languagesText = SettingsUI.Label(header, "Languages", _fonts.Medium, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);

        _actions = SettingsUI.Child(header, "Actions", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _actions.AttachComponent<DrawBatchRoot>();
        _save = Act("Save", true, SaveProfile);
        _cancel = Act("CancelEdit", false, CancelEdit);

        _rule = SettingsUI.Child(header, "Rule", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _rule.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;
        header.ActiveSelf.Value = false;
    }

    private SettingsChip Act(string name, bool lit, Action press)
    {
        var chip = SettingsChip.Build(SettingsUI.Child(_actions!, name, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero),
            _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        GroupBand.PaintAction(chip, string.Empty, true, false, lit);
        chip.Button.Clicked += (_, _) => press();
        return chip;
    }

    private static float LayAct(SettingsChip chip, in LocaleText word, float left)
    {
        string text = word.Resolve();
        ListingStyle.SetText(chip.Text, text);
        float width = MathF.Max(84f, 26f + FavouriteNotice.Ems(text) * 12.35f);
        SettingsUI.SetOffsets(SettingsUI.Rect(chip.Slot), new float2(left, 0f), new float2(left + width, 0f));
        return left + width + PeopleMetrics.PillGap;
    }

    // the line they set themselves, a bubble on the banner trailing two dots down to the face
    private void BuildBubble(Slot header)
    {
        var bubble = SettingsUI.Child(header, "Bubble", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        bubble.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(bubble, DashTheme.Panel.WithAlpha(0.92f), DashTheme.OutlineStrong, BubbleHeight * 0.5f);
        _bubbleText = SettingsUI.Label(bubble, "Text", _fonts.Body, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(10f, 0f), new float2(-10f, 0f), shrinkToFit: true);
        var big = SettingsUI.Child(bubble, "Dot", float2.Zero, float2.Zero, new float2(14f, -10f), new float2(21f, -3f));
        SettingsUI.Panel(big, DashTheme.Panel.WithAlpha(0.92f), DashTheme.OutlineStrong, 3.5f);
        var small = SettingsUI.Child(bubble, "Dot2", float2.Zero, float2.Zero, new float2(20f, -17f), new float2(24f, -13f));
        SettingsUI.Panel(small, DashTheme.Panel.WithAlpha(0.92f), DashTheme.OutlineStrong, 2f);
        _bubble = bubble;
        _bubbleRect = SettingsUI.Rect(bubble);
        bubble.ActiveSelf.Value = false;
    }

    private void BuildTitleHeader(Slot pane)
    {
        var header = SettingsUI.Child(pane, "TitleHeader", new float2(0f, 1f), new float2(1f, 1f),
            new float2(0f, -PeopleMetrics.TitleHeight), float2.Zero);
        header.AttachComponent<DrawBatchRoot>();
        _titleHeader = header;
        _titleBack = SettingsUI.Child(header, "Back", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(0f, -17f), new float2(34f, 17f));
        IconButton(_titleBack, "back", color.Transparent, BackFromTitle);
        _titleText = SettingsUI.Label(header, "Title", _fonts.Strong, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 1f), new float2(44f, 16f), new float2(-8f, 0f), shrinkToFit: true);
        _titleTextRect = SettingsUI.Rect(_titleText.Slot);
        _titleSub = SettingsUI.Label(header, "Sub", _fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0f), new float2(44f, 0f), new float2(-8f, 16f));
        _titleSubRect = SettingsUI.Rect(_titleSub.Slot);
        SettingsUI.Divider(header, "Rule");
        header.ActiveSelf.Value = false;
    }

    private void RebuildHeaders()
    {
        if (_personPane == null || IsDestroyed)
            return;
        _headerDirty = true;
    }

    private void IconButton(Slot cell, string icon, in color rest, Action onClick, color? ink = null)
    {
        var plate = SettingsUI.Panel(cell, rest, color.Transparent, DashTheme.RadiusControl);
        var button = cell.AttachComponent<Button>();
        button.Clicked += (_, _) => onClick();
        var fill = button.AddStateTint(plate.Color, rest, TintBlend.Replace);
        fill.RestColor.Value = rest;
        fill.HoverColor.Value = DashTheme.GlassCardHover;
        fill.PushedColor.Value = DashTheme.GlassCardPressed;
        fill.DisabledColor.Value = rest;
        fill.Apply();
        var glyph = SettingsUI.Child(cell, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-9f, -9f), new float2(9f, 9f));
        var image = glyph.AttachComponent<Image>();
        if (_dashboard != null)
            image.Texture.Target = _dashboard.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = ink ?? DashTheme.Text;
    }

    // WHO IS ON SHOW

    private ProfileInfo? Shown()
    {
        if (_personId.Length == 0)
            return null;
        if (_profile != null && string.Equals(_profile.Id, _personId, StringComparison.Ordinal))
            return _profile;
        if (_profiles.TryGetValue(_personId, out var cached))
            return cached;
        var social = Social;
        if (social == null)
            return null;
        if (string.Equals(_personId, social.SelfId, StringComparison.Ordinal) && _self != null)
            return _self;
        var friend = social.FindFriend(_personId);
        if (friend != null)
        {
            return new ProfileInfo
            {
                Id = friend.UserId, Username = friend.Username, NameColor = friend.NameColor, AvatarHash = friend.AvatarHash,
                AnimatedPictures = friend.AnimatedPictures, StatusText = friend.StatusText, AccountKind = friend.AccountKind, Pinned = friend.Pinned, Note = friend.Note,
                Presence = friend.Presence, StatusMode = friend.Presence?.Mode ?? StatusModes.Offline, Relation = SocialRelations.Friend,
            };
        }
        var request = RequestWith(_personId);
        if (request != null)
            return new ProfileInfo { Id = _personId, Username = request.OtherName };
        for (int i = 0; i < social.Blocks.Count; i++)
        {
            if (string.Equals(social.Blocks[i].UserId, _personId, StringComparison.Ordinal))
                return new ProfileInfo { Id = _personId, Username = social.Blocks[i].Username, Relation = SocialRelations.Blocked };
        }
        return null;
    }

    private string ShownName() => Shown()?.Username is { Length: > 0 } name ? name : "...";

    private bool IsSelf => _personId.Length > 0 && string.Equals(_personId, SelfId, StringComparison.Ordinal);

    // OPENING THINGS

    private void OpenPerson(string userId, PersonTab tab)
    {
        if (string.IsNullOrEmpty(userId))
            return;
        bool same = _pane == PaneView.Person && string.Equals(userId, _personId, StringComparison.Ordinal);
        bool self = string.Equals(userId, SelfId, StringComparison.Ordinal);
        if (self && tab == PersonTab.Chat)
            tab = PersonTab.Profile;
        // someone who is not a friend always opens on their profile (issue 381)
        if (tab == PersonTab.Chat && Social is { IsReady: true } && RelationOf(userId) != SocialRelations.Friend)
            tab = PersonTab.Profile;
        if (!same)
        {
            _profile = _profiles.TryGetValue(userId, out var cached) ? cached : null;
            _messages.Clear();
            _chatLoad = LoadState.Idle;
            _chatHasOlder = false;
            _composeInput?.Cancel();
        }
        _pane = PaneView.Person;
        _personId = userId;
        _paneError = null;
        _paneNotice = null;
        SetTab(tab, force: !same);
        if (!same || _profileLoad != LoadState.Loading)
            LoadProfile(userId);
    }

    private void OpenSelf()
    {
        var id = SelfId;
        if (!string.IsNullOrEmpty(id))
            OpenPerson(id!, PersonTab.Profile);
    }

    private void ResetPane()
    {
        LeaveChat();
        ResetReport(string.Empty);
        _pane = PaneView.Empty;
        _personId = string.Empty;
        _profile = null;
        _paneDirty = true;
        _headerDirty = true;
    }

    private void BackFromTitle()
    {
        if (_pane == PaneView.Pick)
        {
            ClosePicker();
            return;
        }
        if (_pane == PaneView.Report)
        {
            CloseReport();
            return;
        }
    }

    private void SetTab(PersonTab tab, bool force)
    {
        if (!force && _tab == tab)
            return;
        if (_tab == PersonTab.Chat && tab != PersonTab.Chat)
            LeaveChat();
        _tab = tab;
        _paneDirty = true;
        _headerDirty = true;
        if (tab == PersonTab.Chat)
            EnterChat();
        else
            _body?.ResetToTop();
    }

    private async void LoadProfile(string userId)
    {
        var social = Social;
        if (social == null || string.IsNullOrEmpty(userId))
            return;
        if (_profile == null || !string.Equals(_profile.Id, userId, StringComparison.Ordinal))
            _profileLoad = LoadState.Loading;
        _paneDirty = true;
        _headerDirty = true;
        var world = World;
        try
        {
            var result = await social.GetProfileAsync(userId);
            OnUi(world, () =>
            {
                if (result.Success && result.Data != null)
                {
                    _profiles[userId] = result.Data;
                    if (string.Equals(userId, social.SelfId, StringComparison.Ordinal))
                        _self = result.Data;
                    if (string.Equals(userId, _personId, StringComparison.Ordinal))
                    {
                        _profile = result.Data;
                        _profileLoad = LoadState.Loaded;
                    }
                }
                else if (string.Equals(userId, _personId, StringComparison.Ordinal))
                {
                    _profileLoad = LoadState.Error;
                    _paneError = string.IsNullOrWhiteSpace(result.Message) ? PeopleLocale.LoadFailed.Resolve() : result.Message;
                }
                if (_tab != PersonTab.Edit)
                    _paneDirty = true;
                _headerDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                if (!string.Equals(userId, _personId, StringComparison.Ordinal))
                    return;
                _profileLoad = LoadState.Error;
                _paneError = message;
                _paneDirty = true;
            });
        }
    }

    // THE HEADER, FILLED

    private void BindHeader()
    {
        if (_personPane == null || _personHeader == null || _titleHeader == null || _bodyArea == null)
            return;
        // a chat borrowed by the friends page already shows the face and name above it
        bool person = _pane == PaneView.Person && _tab == PersonTab.Edit;
        bool title = _pane is PaneView.Pick or PaneView.Report;
        PeopleShow.Set(_personHeader, person);
        PeopleShow.Set(_titleHeader, title);
        if (person)
            BindPersonHeader();
        else if (title)
            BindTitleHeader();
        else
            _headerHeight = 0f;
        if (_pane == PaneView.Person && _tab == PersonTab.Chat && Social is { IsReady: true } && RelationOf(_personId) != SocialRelations.Friend)
            SetTab(PersonTab.Profile, force: true);

        bool compose = ComposeShown();
        if (_compose != null)
        {
            PeopleShow.Set(_compose, compose);
            SettingsUI.SetOffsets(SettingsUI.Rect(_compose), float2.Zero, new float2(0f, _composeTall));
        }
        SettingsUI.SetOffsets(SettingsUI.Rect(_bodyArea),
            new float2(0f, compose ? _composeTall + 8f : 0f), new float2(0f, -_headerHeight));
        MarkDirty();
    }

    private void BindTitleHeader()
    {
        string title;
        string sub = string.Empty;
        switch (_pane)
        {
            case PaneView.Report:
                title = ReportLocale.Title(ShownName()).Resolve();
                sub = ReportLocale.Sub.Resolve();
                break;
            default:
                title = _pick switch
                {
                    PickPurpose.Banner => PeopleLocale.PickBannerTitle.Resolve(),
                    PickPurpose.Item => PeopleLocale.PickItemTitle.Resolve(),
                    PickPurpose.Report => ReportLocale.PickTitle.Resolve(),
                    _ => PeopleLocale.PickPictureTitle.Resolve(),
                };
                sub = PickPath();
                break;
        }
        const float left = 44f;
        bool hasSub = sub.Length > 0;
        SettingsUI.SetOffsets(_titleTextRect!, new float2(left, hasSub ? 16f : 0f), new float2(-8f, 0f));
        SettingsUI.SetOffsets(_titleSubRect!, new float2(left, 0f), new float2(-8f, 16f));
        ListingStyle.SetText(_titleText!, title);
        ListingStyle.SetText(_titleSub!, sub);
        PeopleShow.Set(_titleSub!.Slot, hasSub);
        _headerHeight = PeopleMetrics.TitleHeight + 10f;
    }

    private void BindPersonHeader()
    {
        var shown = Shown();
        string name = ShownName();
        var tint = PeopleFormat.NameColor(shown?.NameColor);
        string mode = Social?.OwnStatusMode ?? shown?.StatusMode ?? StatusModes.Online;
        float paneWidth = SettingsUI.Rect(_personPane!).ArrangedRect.width;

        bool animate = shown?.AnimatedPictures == true;
        _banner!.Bind(_pictures, shown?.BannerHash, tint, animate);
        _face!.Bind(_pictures, shown?.AvatarHash, name, tint, mode, animate);
        BindBubble(shown?.StatusText ?? string.Empty, paneWidth);
        ListingStyle.SetText(_name!, PeopleFormat.NameWithPronouns(name, shown?.Pronouns));
        ListingStyle.SetTextColor(_name!, tint);
        SettingsUI.SetOffsets(_nameRect!, new float2(PeopleMetrics.NameLeft, -104f), new float2(-BarRoom, -80f));

        float x = PeopleMetrics.NameLeft;
        int tag = 0;
        if (shown != null)
        {
            // our own tags first and ringed, anyone's flair after them - xlinka
            if (AccountKinds.IsBot(shown.AccountKind))
                x += _tags[tag++].Place(PeopleLocale.ChipBot.Resolve(), PeopleFormat.BotTint, x, 108f, TagHeight, system: true) + 6f;
            if (shown.IsStaff)
                x += _tags[tag++].Place(PeopleLocale.ChipStaff.Resolve(), DashTheme.Accent, x, 108f, TagHeight, system: true) + 6f;
            if (shown.IsModerator)
                x += _tags[tag++].Place(PeopleLocale.ChipModerator.Resolve(), DashTheme.Positive, x, 108f, TagHeight, system: true) + 6f;
            if (shown.AgeVerified)
                x += _tags[tag++].Place(PeopleLocale.ChipAdult.Resolve(), DashTheme.Warning, x, 108f, TagHeight, system: true) + 6f;
            if (!string.IsNullOrEmpty(shown.SupporterTier) && tag < TagCount)
                x += _tags[tag++].Place(shown.SupporterTier!, PeopleFormat.ParseColor(shown.SupporterColor, DashTheme.Warning), x, 108f, TagHeight) + 6f;
        }
        for (int i = tag; i < TagCount; i++)
            _tags[i].Place(string.Empty, DashTheme.Field, 0f, 0f, 0f);
        string languages = PeopleFormat.LanguageCodes(shown?.Languages ?? (IReadOnlyList<string>)Array.Empty<string>());
        ListingStyle.SetText(_languagesText!, languages);
        PeopleShow.Set(_languagesText!.Slot, languages.Length > 0);
        SettingsUI.SetOffsets(SettingsUI.Rect(_languagesText.Slot), new float2(x + (tag > 0 ? 4f : 0f), -(108f + TagHeight)), new float2(-BarRoom, -108f));
        ListingStyle.SetText(_modeText!, PeopleFormat.StatusLabel(mode));

        float y = PeopleMetrics.FaceTop + PeopleMetrics.FaceSize + ModeHeight + 2f + RowGap;
        float height = PeopleMetrics.ActionHeight;
        SettingsUI.SetOffsets(SettingsUI.Rect(_actions!), new float2(0f, -(y + height)), new float2(-BarRoom, -y));
        LayAct(_cancel!, PeopleLocale.Cancel, LayAct(_save!, PeopleLocale.Save, 0f));
        y += height + RowGap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_rule!), new float2(0f, -(y + 1f)), new float2(-BarRoom, -y));
        _headerHeight = y + 1f + 10f;
    }

    // one line, sized to its words up to most of the banner, gone when they set none
    private void BindBubble(string said, float paneWidth)
    {
        said = said.Trim();
        PeopleShow.Set(_bubble!, said.Length > 0);
        if (said.Length == 0)
            return;
        const float left = BubbleLeft;
        float room = MathF.Max(120f, (paneWidth - left - 14f) * 0.7f);
        float width = MathF.Min(room, 22f + said.Length * DashTheme.FontSmall * 0.58f);
        SettingsUI.SetOffsets(_bubbleRect!, new float2(left, -(BubbleTop + BubbleHeight)), new float2(left + width, -BubbleTop));
        ListingStyle.SetText(_bubbleText!, said);
    }

    // THE BODY

    private void RebuildPane()
    {
        if (_body == null || IsDestroyed)
            return;
        _bodyItems.ClearAll();
        if (!SignedIn)
        {
            _headerDirty = true;
            return;
        }

        if (!string.IsNullOrEmpty(_paneError))
            _bodyItems.AddRoot(new PeopleNoteItem("error", _paneError!) { Tint = DashTheme.Negative, Wrap = true, Height = 40f });
        if (_paneError == PeopleLocale.AnimatedPerk.Resolve())
            _bodyItems.AddRoot(new PeopleLinkItem("link.patreon", PeopleLocale.SupportPatreon) { Action = PeopleAction.OpenPatreon, Lit = true });
        if (!string.IsNullOrEmpty(_paneNotice))
            _bodyItems.AddRoot(new PeopleNoteItem("notice", _paneNotice!) { Tint = DashTheme.Positive });

        switch (_pane)
        {
            case PaneView.Person:
                if (_tab == PersonTab.Chat)
                    BuildChatItems();
                else if (_tab == PersonTab.Edit)
                    BuildEditItems();
                break;
            case PaneView.Pick:
                BuildPickItems();
                break;
            case PaneView.Report:
                BuildReportItems();
                break;
        }
        _body.RefreshValues();
        _headerDirty = true;
        MarkDirty();
    }

    private float BodyWidth()
    {
        float width = _body?.Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        if (width > 40f)
            return width;
        float pane = _personPane != null ? SettingsUI.Rect(_personPane).ArrangedRect.width : 0f;
        return pane > 40f ? pane - BarRoom : 480f;
    }

    // stable tint per world name, same world same colour across profiles
    internal static color WorldTint(string name)
    {
        uint hash = 2166136261;
        for (int i = 0; i < name.Length; i++)
            hash = (hash ^ char.ToLowerInvariant(name[i])) * 16777619;
        return (hash % 3) switch
        {
            0 => DashTheme.IconBlue,
            1 => DashTheme.IconTeal,
            _ => DashTheme.IconPink,
        };
    }

    // PRESSES

    internal void Press(ListingItem item, int index)
    {
        if (IsDestroyed)
            return;
        switch (item)
        {
            case PeopleLinkItem { Action: PeopleAction.OpenPatreon }:
                Lumora.Core.Components.Utility.WebLink.AskToOpen(PatreonPage, PeopleLocale.PatreonReason.Resolve());
                break;
            case PeopleInviteMessageItem invite:
                PressInvite(invite, index);
                break;
            case PeopleItemMessageItem sent:
                if (index == 2)
                    OpenMessageMenu(sent.Message);
                else if (sent.Failed)
                    Retry(sent.Message.Id);
                else if (index == 1)
                    KeepFromChat(sent);
                else
                    SpawnFromChat(sent);
                break;
            case PeopleMessageItem typed:
                if (index == 1)
                    OpenMessageMenu(typed.Message);
                else if (typed.Failed)
                    Retry(typed.Message.Id);
                break;
            case PeopleVoiceItem voice:
                if (index == 2)
                    OpenMessageMenu(voice.Message);
                else if (index == 1)
                    ToggleVoice(voice);
                else if (voice.Failed)
                    Retry(voice.Message.Id);
                break;
            case PeopleActionsItem actions:
                if (index >= 0 && index < actions.Buttons.Count)
                    Act(actions.Buttons[index].Action);
                break;
            case PeopleSegmentItem segment:
                segment.Write?.Invoke(index);
                _body?.RefreshValues();
                break;
            case PeoplePictureItem picture:
                if (index == 0)
                    OpenPicker(picture.Banner ? PickPurpose.Banner : PickPurpose.Picture);
                else
                    ClearPicture(picture.Banner);
                break;
            case PeopleLanguagesItem languages:
                if (index < languages.Codes.Count)
                    RemoveLanguage(languages.Codes[index]);
                else
                    PickLanguage();
                break;
            case PeopleChoiceItem choice:
                Act(index == 0 ? choice.Primary : choice.Secondary);
                break;
            case PeoplePronounsItem:
                PickPronouns();
                break;
            case PeopleTileRowItem tiles:
                if (index >= 0 && index < tiles.Tiles.Count)
                    PickTile(tiles.Tiles[index]);
                break;
            case ReportCategoriesItem:
                PickReportCategory(index);
                break;
            case ReportPictureItem:
                if (index == 0)
                    TakeReportPicture();
                else if (index == 1)
                    ChooseReportPhoto();
                else
                    RemoveReportPicture();
                break;
            case ReportSendItem:
                if (index == 0)
                    SendReport();
                else
                    CloseReport();
                break;
            case ReportThanksItem:
                CloseReport();
                break;
        }
    }

    private void Act(PeopleAction action)
    {
        switch (action)
        {
            case PeopleAction.AddFriend:
                AddFriend(_personId);
                break;
            case PeopleAction.Accept:
                AcceptShownRequest();
                break;
            case PeopleAction.LoadOlder:
                LoadOlder();
                break;
            case PeopleAction.ChooseZone:
                PickZone();
                break;
            case PeopleAction.LocalZone:
                UseLocalZone();
                break;
            case PeopleAction.Save:
                SaveProfile();
                break;
            case PeopleAction.CancelEdit:
                CancelEdit();
                break;
        }
    }

    // THE CALLS

    private async void Run(Func<ISocialService, Task<ApiResponse>> call, Action? onSuccess = null)
    {
        var social = Social;
        if (social == null)
            return;
        var world = World;
        string person = _personId;
        try
        {
            var result = await call(social);
            OnUi(world, () =>
            {
                if (result.Success)
                {
                    _paneError = null;
                    onSuccess?.Invoke();
                    if (_pane == PaneView.Person && person.Length > 0 && string.Equals(person, _personId, StringComparison.Ordinal))
                        LoadProfile(person);
                }
                else
                {
                    _paneError = string.IsNullOrWhiteSpace(result.Message) ? PeopleLocale.ActionFailed.Resolve() : result.Message;
                }
                _paneDirty = true;
                _headerDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                _paneError = message;
                _paneDirty = true;
            });
        }
    }

    private void AddFriend(string userId)
    {
        if (!string.IsNullOrEmpty(userId))
            Run(async s => await s.SendRequestAsync(userId));
    }

    private void AcceptShownRequest()
    {
        var request = RequestWith(_personId);
        if (request != null && request.Incoming)
            Run(async s => await s.AcceptAsync(request.Id));
    }
}
