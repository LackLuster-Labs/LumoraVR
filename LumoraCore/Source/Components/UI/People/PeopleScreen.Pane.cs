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
    private PaneView _pane = PaneView.Empty;
    private string _personId = string.Empty;
    private PersonTab _tab = PersonTab.Profile;
    private ProfileInfo? _profile;
    private LoadState _profileLoad = LoadState.Idle;
    private string? _paneError;
    private string? _paneNotice;
    private readonly Dictionary<string, ProfileInfo> _profiles = new(StringComparer.Ordinal);

    private Slot? _titleHeader;
    private Slot? _bodyArea;
    private ListingView? _body;
    private DashScrollbar? _bodyBar;
    private readonly ListingItemSource _bodyItems = new();
    private float _headerHeight;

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
        BuildTitleHeader(pane);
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
                Id = friend.UserId,
                Username = friend.Username,
                NameColor = friend.NameColor,
                AvatarHash = friend.AvatarHash,
                AnimatedPictures = friend.AnimatedPictures,
                StatusText = friend.StatusText,
                AccountKind = friend.AccountKind,
                Pinned = friend.Pinned,
                Note = friend.Note,
                Presence = friend.Presence,
                StatusMode = friend.Presence?.Mode ?? StatusModes.Offline,
                Relation = SocialRelations.Friend,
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
            // chat-to-chat never passes LeaveChat, so drop the reply here or it tags along to the next person which is bad. - vix
            SetReply(null);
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
        if (_personPane == null || _titleHeader == null || _bodyArea == null)
            return;
        // a chat borrowed by the friends page already shows the face and name above it
        bool title = _pane is PaneView.Pick or PaneView.Report;
        PeopleShow.Set(_titleHeader, title);
        if (title)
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
        bool replying = compose && _replyId.Length > 0;
        // reply goes above compose box with a 4 px gap - vix
        if (_replyBar != null)
        {
            PeopleShow.Set(_replyBar, replying);
            SettingsUI.SetOffsets(SettingsUI.Rect(_replyBar), new float2(0f, _composeTall + 4f),
                new float2(0f, _composeTall + 4f + PeopleMetrics.ReplyBarHeight));
        }
        // this fixes messages being pushed underneath/behind the reply bar. - vix
        float below = !compose ? 0f : _composeTall + 8f + (replying ? PeopleMetrics.ReplyBarHeight + 4f : 0f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_bodyArea), new float2(0f, below), new float2(0f, -_headerHeight));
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
                title = _pick == PickPurpose.Report ? ReportLocale.PickTitle.Resolve() : PeopleLocale.PickItemTitle.Resolve();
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
        if (!string.IsNullOrEmpty(_paneNotice))
            _bodyItems.AddRoot(new PeopleNoteItem("notice", _paneNotice!) { Tint = DashTheme.Positive });

        switch (_pane)
        {
            case PaneView.Person:
                if (_tab == PersonTab.Chat)
                    BuildChatItems();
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
                else if (index == 2)
                    ToggleReply(typed.Message);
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
