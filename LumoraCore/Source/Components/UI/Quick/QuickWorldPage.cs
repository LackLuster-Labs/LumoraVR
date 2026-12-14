// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one world: its picture, words and labels, and up to three ways in that each say where they go
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickWorldPage : QuickPage
{
    private const float LeftWidth = 384f;
    // the picture ends where the three slots for the ways in start, so the two columns share that line
    private const float PictureHeight = ButtonsTop;
    private const float RightLeft = LeftWidth + 20f;
    private const float ButtonHeight = 56f;
    private const float ButtonGap = 8f;
    // the three ways in end on the page's floor, level with Save on the left
    private const float ButtonsTop = QuickMenu.BodyHeight - 3f * ButtonHeight - 2f * ButtonGap;
    private const float StatusHeight = 26f;
    private const float ChipHeight = 22f;
    private const float Face = 28f;
    private const int MaxChips = 6;
    private const int MaxFaces = 6;

    private QuickWorldEntry? _entry;
    private string? _friendId;
    private Slot? _placeholder;
    private GradientPanel? _placeholderFill;
    private Text? _letter;
    private Slot? _imageSlot;
    private RawImage? _image;
    private Text? _creator;
    private Text? _description;
    private Text? _live;
    private Slot? _chipRow;
    private Slot? _faceRow;
    private Text? _status;
    private SettingsChip? _cancel;
    private int _firstWay = -1;
    private QuickTile? _friend;
    private QuickTile? _busiest;
    private QuickTile? _private;
    private QuickTile? _save;
    private readonly List<(Slot Slot, Text Text)> _chips = new();
    private readonly List<(Slot Slot, PeopleAvatar Avatar, Button Button)> _faces = new();
    private readonly List<FriendInfo> _faceFriends = new();

    private readonly object _gate = new();
    private Task<PublishedWorlds.Opened>? _starting;
    private string? _startNote;
    private bool _startFailed;
    private Task<ListAnswer>? _saving;
    private string? _saveFailure;
    private DateTime _joinedAt = DateTime.MaxValue;
    private string _joiningHost = string.Empty;
    private string? _joinRefusal;

    public override LocaleText Title => LocaleText.Plain(_entry?.Name ?? string.Empty);

    internal QuickWorldEntry? Entry => _entry;
    internal QuickTile? FriendButton => _friend;
    internal QuickTile? BusiestButton => _busiest;
    internal QuickTile? PrivateButton => _private;
    internal QuickTile? SaveButton => _save;
    public string StatusShown => _status != null && _status.Slot.ActiveSelf.Value ? _status.Content.Value : string.Empty;
    public string DescriptionShown => _description?.Content.Value ?? string.Empty;
    public string LiveShown => _live?.Content.Value ?? string.Empty;

    public List<string> ChipsShown
    {
        get
        {
            var words = new List<string>();
            foreach (var chip in _chips)
            {
                if (chip.Slot.ActiveSelf.Value)
                    words.Add(chip.Text.Content.Value);
            }
            return words;
        }
    }

    internal void Open(QuickWorldEntry entry)
    {
        if (_entry == null || !string.Equals(_entry.Key, entry.Key, StringComparison.Ordinal))
        {
            _friendId = null;
            _joinRefusal = null;
            _joinedAt = DateTime.MaxValue;
            lock (_gate)
            {
                _startNote = null;
                _saveFailure = null;
            }
        }
        _entry = entry;
        if (entry.Published)
            _ = WorldDirectory.GetWorldAsync(entry.WorldId!);
    }

    protected override void Build(Slot root, Dashboard dash)
    {
        var left = SettingsUI.Child(root, "Left", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(LeftWidth, 0f));
        var art = SettingsUI.Child(left, "Picture", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -PictureHeight), float2.Zero);
        art.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(art, color.White, color.Transparent, DashTheme.RadiusCard);
        var mask = art.AttachComponent<Mask>();
        mask.StencilMasking.Value = true;
        mask.ShowShape.Value = false;
        _placeholder = SettingsUI.Fill(art, "Placeholder");
        _placeholderFill = _placeholder.AttachComponent<GradientPanel>();
        _letter = SettingsUI.FillLabel(_placeholder, "Letter", Bold(dash), 64f, DashTheme.TextMuted, TextHorizontalAlignment.Center);
        QuickCentre.Ink(_letter).HitTarget.Value = false;
        _imageSlot = SettingsUI.Fill(art, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.Cover.Value = true;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;

        // under the picture the label chips, each as wide as its word, then the live line and friends faces, stacked
        // from the top with no hole for a missing one down to Save, which sits level with the last way in
        var under = SettingsUI.Fill(left, "Under", 0f, ButtonHeight + 10f, 0f, PictureHeight + 12f);
        under.AttachComponent<DrawBatchRoot>();
        var lines = QuickCentre.Column(under, "Lines", 10f, along: MainAxisAlignment.Start);
        var chips = QuickCentre.Strip(lines, "Chips", 6f);
        _chipRow = chips;
        for (int i = 0; i < MaxChips; i++)
        {
            var chip = QuickCentre.Lines(chips, "Chip" + i, 0f);
            var layout = chip.GetComponent<VerticalLayout>()!;
            layout.PaddingLeft.Value = 9f;
            layout.PaddingRight.Value = 9f;
            layout.PaddingTop.Value = 3f;
            layout.PaddingBottom.Value = 3f;
            SettingsUI.Panel(chip, DashTheme.Surface, DashTheme.Outline, ChipHeight * 0.5f);
            var text = QuickCentre.Word(chip, "Text", Semibold(dash), DashTheme.FontLabel, DashTheme.Text);
            chip.ActiveSelf.Value = false;
            _chips.Add((chip, text));
        }

        _live = QuickCentre.Shrink(QuickCentre.Word(lines, "Live", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left));
        var faces = QuickCentre.Strip(lines, "Faces", 6f);
        _faceRow = faces;
        for (int i = 0; i < MaxFaces; i++)
        {
            var box = QuickCentre.Box(faces, "Face" + i, Face, Face);
            var avatar = PeopleAvatar.Build(box, Semibold(dash), Face, 2f, 0f, 12f);
            var button = box.AttachComponent<Button>();
            int index = i;
            button.Clicked += (_, _) => PickFriend(index);
            box.ActiveSelf.Value = false;
            _faces.Add((box, avatar, button));
        }

        var saveHost = SettingsUI.Child(left, "Save", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, ButtonHeight));
        saveHost.AttachComponent<DrawBatchRoot>();
        _save = QuickTile.Inline(dash, saveHost, "star", ActionColour.Of(ActionColour.Keep), QuickWorldLocale.Save, PressSave);

        var right = SettingsUI.Child(root, "Right", float2.Zero, float2.One, new float2(RightLeft, 0f), float2.Zero);
        // the page title already names the world, the column starts with who made it
        _creator = SettingsUI.Label(right, "Creator", Semibold(dash), DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -24f), new float2(0f, 0f), shrinkToFit: true);
        _creator.HitTarget.Value = false;
        _description = SettingsUI.Label(right, "Description", Regular(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(ButtonsTop - StatusHeight - 14f)), new float2(0f, -32f));
        _description.WordWrap.Value = true;
        _description.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _description.HitTarget.Value = false;

        _friend = Button(dash, right, 0, "friends", ActionColour.Of(ActionColour.Friends), QuickWorldLocale.JoinAFriend, PressFriend);
        _busiest = Button(dash, right, 1, "worlds", ActionColour.Of(ActionColour.Join), QuickWorldLocale.JoinBusiest, PressBusiest);
        _private = Button(dash, right, 2, "lock", ActionColour.Of(ActionColour.Host), QuickWorldLocale.StartPrivate, PressPrivate);

        // what a press is doing, just over the ways in, LayWays moves it down with them
        var statusTop = ButtonsTop - StatusHeight - 6f;
        _status = QuickCentre.Ink(SettingsUI.Label(right, "Status", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(statusTop + StatusHeight)), new float2(-104f, -statusTop), shrinkToFit: true));
        _status.HitTarget.Value = false;
        _status.Slot.ActiveSelf.Value = false;
        var cancelHost = SettingsUI.Child(right, "Cancel", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-96f, -(statusTop + StatusHeight)), new float2(0f, -statusTop));
        _cancel = SettingsChip.Build(cancelHost, Semibold(dash), DashTheme.FontSmall, DashTheme.RadiusControl);
        QuickCentre.Ink(_cancel.Text);
        LocaleTextRegistry.Bind(_cancel.Text, QuickWorldLocale.Cancel);
        _cancel.Button.Clicked += (_, _) =>
        {
            JoinFlow.Cancel();
            Poll();
        };
        cancelHost.ActiveSelf.Value = false;
    }

    private static QuickTile Button(Dashboard dash, Slot right, int index, string icon, in color hue, in LocaleText label, Action press)
    {
        var host = SettingsUI.Child(right, "Way" + index, new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        host.AttachComponent<DrawBatchRoot>();
        PlaceWay(host, index);
        return QuickTile.Inline(dash, host, icon, hue, label, press);
    }

    private static float WayTop(int index) => ButtonsTop + index * (ButtonHeight + ButtonGap);

    private static void PlaceWay(Slot host, int index)
    {
        float top = WayTop(index);
        SettingsUI.SetOffsets(SettingsUI.Rect(host), new float2(0f, -(top + ButtonHeight)), new float2(0f, -top));
    }

    // the private start keeps the bottom, level with Save, the joins stack up from it with no hole for one that's
    // gone. the words and the status line come down to whatever is top
    private void LayWays(bool friend, bool open)
    {
        int index = 2;
        if (open)
            PlaceWay(_busiest!.Slot, --index);
        if (friend)
            PlaceWay(_friend!.Slot, --index);
        ListingStyle.SetActive(_busiest!.Slot, open);
        ListingStyle.SetActive(_friend!.Slot, friend);
        if (index == _firstWay)
            return;
        _firstWay = index;
        float first = WayTop(index);
        float statusTop = first - StatusHeight - 6f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_status!.Slot), new float2(2f, -(statusTop + StatusHeight)), new float2(-104f, -statusTop));
        SettingsUI.SetOffsets(SettingsUI.Rect(_cancel!.Slot), new float2(-96f, -(statusTop + StatusHeight)), new float2(0f, -statusTop));
        SettingsUI.SetOffsets(SettingsUI.Rect(_description!.Slot), new float2(0f, -(first - StatusHeight - 14f)), new float2(0f, -32f));
    }

    private void PickFriend(int index)
    {
        if (index < _faceFriends.Count)
            _friendId = _faceFriends[index].UserId;
        Poll();
    }

    private void PressFriend()
    {
        var pick = _entry?.FriendPick(_friendId);
        if (pick is { } found)
            Join(found.Session);
    }

    private void PressBusiest()
    {
        if (_entry?.Busiest is { } session)
            Join(session);
    }

    private void Join(LiveSession session)
    {
        _joinRefusal = QuickWorldJoin.Join(session);
        _joiningHost = QuickWorldWords.HostOf(session);
        _joinedAt = _joinRefusal == null ? DateTime.UtcNow : DateTime.MaxValue;
        Poll();
    }

    private void PressPrivate()
    {
        var entry = _entry;
        if (entry?.WorldId == null || _starting is { IsCompleted: false })
            return;
        string name = entry.Name;
        lock (_gate)
        {
            _startNote = QuickWorldLocale.Starting(name).Resolve();
            _startFailed = false;
        }
        _starting = QuickWorldJoin.StartPrivate(entry.WorldId);
        _starting.ContinueWith(task =>
        {
            var opened = task.IsCompletedSuccessfully ? task.Result : null;
            lock (_gate)
            {
                bool ok = opened?.World != null;
                _startFailed = !ok;
                _startNote = ok ? QuickWorldLocale.Started(name).Resolve()
                    : QuickWorldLocale.StartFailed(PublishedWorldWords.Problem(opened?.Code, opened?.Message)).Resolve();
            }
        }, TaskScheduler.Default);
        Poll();
    }

    private void PressSave()
    {
        var entry = _entry;
        if (entry?.WorldId == null || !entry.Published || _saving is { IsCompleted: false })
            return;
        string worldId = entry.WorldId;
        lock (_gate)
            _saveFailure = null;
        _saving = WorldDirectory.IsSaved(worldId) ? Unsave(worldId) : Save(worldId);
        _saving.ContinueWith(task =>
        {
            var answer = task.IsCompletedSuccessfully ? task.Result : null;
            if (answer is { Ok: true })
                return;
            lock (_gate)
                _saveFailure = QuickWorldLocale.SaveFailed(answer?.Error ?? QuickWorldLocale.NoAnswer.Resolve()).Resolve();
        }, TaskScheduler.Default);
        Poll();
    }

    // into the first of my lists, a person with none gets one made for it
    private static async Task<ListAnswer> Save(string worldId)
    {
        var lists = WorldDirectory.Lists;
        string? listId = lists.Count > 0 ? lists[0].Id : null;
        if (listId == null)
        {
            var made = await WorldDirectory.CreateListAsync(QuickWorldLocale.DefaultList.Resolve()).ConfigureAwait(false);
            if (!made.Ok || made.List == null)
                return made;
            listId = made.List.Id;
        }
        return await WorldDirectory.SaveAsync(listId, worldId).ConfigureAwait(false);
    }

    // out of every list it is in, so Saved never stays lit after a press
    private static async Task<ListAnswer> Unsave(string worldId)
    {
        ListAnswer? last = null;
        foreach (var list in WorldDirectory.ListsHolding(worldId))
        {
            last = await WorldDirectory.UnsaveAsync(list.Id, worldId).ConfigureAwait(false);
            if (!last.Ok)
                return last;
        }
        return last ?? new ListAnswer(null, null);
    }

    protected override void OnShown()
    {
        WorldDirectory.Wake();
        Poll();
    }

    protected override void Poll()
    {
        var feed = Menu?.WorldFeed;
        if (_entry == null || feed == null || _creator == null)
            return;
        feed.Tick(PollInterval);
        var entry = feed.Reread(_entry);
        _entry = entry;

        ListingStyle.SetText(_creator, QuickWorldWords.CreatorLine(entry));
        ListingStyle.SetText(_description!, entry.Description.Length > 0 ? entry.Description : QuickWorldLocale.NoDescription.Resolve());
        ListingStyle.SetTextColor(_description!, entry.Description.Length > 0 ? DashTheme.Text : DashTheme.TextMuted);
        ShowPicture(feed.Pictures.For(entry), entry.Name);
        ShowChips(entry);
        ShowLive(entry, feed);

        bool signedIn = feed.SignedIn;
        ShowWays(entry);
        if (!entry.Published)
            Way(_private!, QuickWorldLocale.StartPrivate.Resolve(), QuickWorldLocale.NotPublished.Resolve(), false);
        else if (!signedIn)
            Way(_private!, QuickWorldLocale.StartPrivate.Resolve(), QuickWorldLocale.SignInFirst.Resolve(), false);
        else
            Way(_private!, QuickWorldLocale.StartPrivate.Resolve(), QuickWorldLocale.StartPrivateNote.Resolve(), _starting is not { IsCompleted: false });
        ShowSave(entry, signedIn);
        ShowStatus();
    }

    private static void Way(QuickTile tile, string label, string note, bool available)
    {
        tile.SetText(label);
        tile.SetNote(note);
        tile.SetAvailable(available ? null : note);
    }

    // one join when the friend's session is the busiest open one or no friend is in, none when nobody is in at all.
    // a world with people but no room keeps the busiest button to say so
    private void ShowWays(QuickWorldEntry entry)
    {
        var pick = entry.FriendPick(_friendId) ?? entry.FriendPick();
        var busiest = entry.Busiest;
        bool friend = pick != null;
        bool open = busiest != null
            ? pick is not { } found || !string.Equals(found.Session.SessionId, busiest.SessionId, StringComparison.Ordinal)
            : !friend && entry.Sessions.Count > 0;
        if (friend)
            ShowFriend(pick!.Value);
        if (open)
            ShowBusiest(entry);
        LayWays(friend, open);
    }

    private void ShowFriend((LiveSession Session, FriendInfo Friend) found)
    {
        var block = WorldDirectory.CanJoin(found.Session);
        string note = block switch
        {
            JoinBlock.None => QuickWorldLocale.FriendWhere(QuickWorldWords.HostOf(found.Session), found.Session.People, found.Session.Capacity).Resolve(),
            JoinBlock.Full => QuickWorldLocale.FullWait.Resolve(),
            _ => QuickWorldWords.Block(block),
        };
        Way(_friend!, QuickWorldLocale.JoinFriend(found.Friend.Username).Resolve(), note,
            block is JoinBlock.None or JoinBlock.AlreadyHere or JoinBlock.Full);
    }

    private void ShowBusiest(QuickWorldEntry entry)
    {
        if (entry.Busiest is not { } session)
        {
            Way(_busiest!, QuickWorldLocale.JoinBusiest.Resolve(), QuickWorldLocale.NoOpenSession.Resolve(), false);
            return;
        }
        Way(_busiest!, QuickWorldLocale.JoinSession(QuickWorldWords.HostOf(session)).Resolve(),
            QuickWorldLocale.BusiestWhere(session.People, session.Capacity).Resolve(), true);
    }

    private void ShowSave(QuickWorldEntry entry, bool signedIn)
    {
        if (!entry.Published)
        {
            Way(_save!, QuickWorldLocale.Save.Resolve(), QuickWorldLocale.SaveNotPublished.Resolve(), false);
            _save!.SetLit(false);
            return;
        }
        if (!signedIn)
        {
            Way(_save!, QuickWorldLocale.Save.Resolve(), QuickWorldLocale.SaveSignedOut.Resolve(), false);
            _save!.SetLit(false);
            return;
        }
        bool saved = WorldDirectory.IsSaved(entry.WorldId!);
        string note;
        if (saved)
        {
            var holding = WorldDirectory.ListsHolding(entry.WorldId!);
            note = QuickWorldLocale.SavedNote(holding.Count > 0 ? holding[0].Name : QuickWorldLocale.DefaultList.Resolve()).Resolve();
        }
        else
            note = QuickWorldLocale.SaveNote.Resolve();
        Way(_save!, (saved ? QuickWorldLocale.Saved : QuickWorldLocale.Save).Resolve(), note, _saving is not { IsCompleted: false });
        _save!.SetLit(saved);
    }

    private void ShowStatus()
    {
        string text = string.Empty;
        var tone = DashTheme.TextDim;
        bool cancel = false;
        // only a join pressed on this page speaks here, the shared flow also carries orb and invite joins
        bool mine = _joinedAt != DateTime.MaxValue;
        var stage = mine ? JoinFlow.Stage : JoinStage.Idle;
        var loader = Engine.Current?.WorldLoadingService;
        string? startNote;
        string? saveFailure;
        bool startFailed;
        lock (_gate)
        {
            startNote = _startNote;
            saveFailure = _saveFailure;
            startFailed = _startFailed;
        }
        if (_joinRefusal != null)
        {
            text = _joinRefusal;
            tone = DashTheme.Warning;
        }
        else if (stage == JoinStage.Joining)
        {
            float progress = JoinFlow.Progress;
            text = QuickWorldLocale.Joining(_joiningHost).Resolve() + "  " + JoinFlow.StageText + (progress > 0f ? $" {progress * 100f:0}%" : string.Empty);
            cancel = true;
        }
        else if (stage == JoinStage.Waiting)
        {
            text = JoinFlow.StageText + ": " + _joiningHost;
            cancel = true;
        }
        else if (stage == JoinStage.Failed && JoinFlow.Failure is { } failure && loader != null && loader.LastFailedAt >= _joinedAt)
        {
            text = QuickWorldLocale.JoinFailed(failure.Title).Resolve() + (failure.Hint.Length > 0 ? " " + failure.Hint : string.Empty);
            tone = DashTheme.Warning;
        }
        else if (saveFailure != null)
        {
            text = saveFailure;
            tone = DashTheme.Warning;
        }
        else if (startNote != null)
        {
            text = startNote;
            tone = startFailed ? DashTheme.Warning : DashTheme.TextDim;
        }
        ListingStyle.SetText(_status!, text);
        ListingStyle.SetTextColor(_status!, tone);
        ListingStyle.SetActive(_status!.Slot, text.Length > 0);
        ListingStyle.SetActive(_cancel!.Slot, cancel);
    }

    private void ShowChips(QuickWorldEntry entry)
    {
        int shown = 0;
        foreach (var (word, tone) in QuickWorldWords.Chips(entry))
        {
            if (shown >= MaxChips)
                break;
            var (slot, text) = _chips[shown];
            ListingStyle.SetText(text, word);
            ListingStyle.SetTextColor(text, tone);
            ListingStyle.SetActive(slot, true);
            shown++;
        }
        for (int i = shown; i < MaxChips; i++)
            ListingStyle.SetActive(_chips[i].Slot, false);
        ListingStyle.SetActive(_chipRow!, shown > 0);
    }

    private void ShowLive(QuickWorldEntry entry, QuickWorldFeed feed)
    {
        string line = (entry.People switch
        {
            0 => QuickWorldLocale.Nobody,
            1 => QuickWorldLocale.OnePersonNow,
            _ => QuickWorldLocale.PeopleNow(entry.People),
        }).Resolve();
        if (entry.Visits > 0)
            line += "  ·  " + QuickWorldLocale.Visits(entry.Visits).Resolve();
        ListingStyle.SetText(_live!, line);

        _faceFriends.Clear();
        foreach (var friend in entry.Friends)
        {
            if (_faceFriends.Count >= MaxFaces)
                break;
            if (!_faceFriends.Exists(f => string.Equals(f.UserId, friend.UserId, StringComparison.Ordinal)))
                _faceFriends.Add(friend);
        }
        var picked = entry.FriendPick(_friendId) ?? entry.FriendPick();
        for (int i = 0; i < MaxFaces; i++)
        {
            bool on = i < _faceFriends.Count;
            ListingStyle.SetActive(_faces[i].Slot, on);
            if (!on)
                continue;
            var friend = _faceFriends[i];
            bool chosen = picked is { } p && string.Equals(p.Friend.UserId, friend.UserId, StringComparison.Ordinal);
            _faces[i].Avatar.Bind(feed.Faces, friend.AvatarHash, friend.Username,
                chosen ? ActionColour.Of(ActionColour.Friends) : PeopleFormat.NameColor(friend.NameColor), null);
            if (_faces[i].Button.Tip.Value != friend.Username)
                _faces[i].Button.Tip.Value = friend.Username;
        }
        ListingStyle.SetActive(_faceRow!, _faceFriends.Count > 0);
    }

    private static void SetColor(Sync<color> field, in color value)
    {
        if (field.Value != value)
            field.Value = value;
    }

    private void ShowPicture(IAssetProvider<TextureAsset>? texture, string name)
    {
        if (_image == null)
            return;
        if (!ReferenceEquals(_image.Texture.Target, texture))
            _image.Texture.Target = texture!;
        bool art = PeoplePictureCache.Ready(texture);
        ListingStyle.SetActive(_imageSlot!, art);
        ListingStyle.SetActive(_placeholder!, !art);
        if (art)
            return;
        var tone = ActionColour.Of(ActionColour.FromName(name));
        var dim = new color(tone.r * 0.35f, tone.g * 0.35f, tone.b * 0.35f, 1f);
        SetColor(_placeholderFill!.TopLeft, dim);
        SetColor(_placeholderFill.TopRight, dim);
        SetColor(_placeholderFill.BottomLeft, DashTheme.Field);
        SetColor(_placeholderFill.BottomRight, DashTheme.Field);
        ListingStyle.SetText(_letter!, QuickWorldCard.Initial(name));
    }
}
