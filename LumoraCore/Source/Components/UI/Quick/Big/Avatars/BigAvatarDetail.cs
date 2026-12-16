// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigAvatarDetail
{
    private const float LeftWidth = 270f;
    private const float Gap = 14f;
    private const float Space = 8f;
    private const float ArtInset = 6f;
    private const float StateHeight = 94f;
    private const float FactHeight = 26f;
    private const float WhoHeight = 94f;
    private const float FoldUnder = 620f;

    public readonly Slot Slot;
    private readonly BigAvatarsPage _page;
    private readonly BigPane _pane;
    private readonly Slot _artCard;
    private readonly BigAvatarArt _art;
    private readonly Slot _state;
    private readonly RoundedPanel _statePlate;
    private readonly Text _stateHead;
    private readonly Text _stateLine;
    private readonly BigAction _wear;
    private readonly Slot _about;
    private readonly (Slot Slot, Text Name, Text Value)[] _facts;
    private readonly Slot _who;
    private readonly Text _whoLine;
    private readonly BigAction _shareButton;
    private readonly BigAction _start;
    private readonly BigAction _pin;
    private readonly BigAction _rename;
    private readonly BigAction _more;
    private readonly BigAction[] _stack;
    private readonly Slot _morePanel;
    private readonly BigAction _moreShare;
    private readonly BigAction _moreDelete;
    private AvatarShelf.Avatar _avatar;
    private BigAvatarPictures.Picture? _picture;
    private string? _heldHash;
    private float2 _room;
    private float _artShape = 1f;
    private int _factCount;
    private bool _busy;

    public bool MoreOpen => _morePanel.ActiveSelf.Value;
    public string StateHead => _stateHead.Content.Value;
    public string StateLine => _stateLine.Content.Value;
    public string WhoLine => _whoLine.Content.Value;
    public BigAction WearButton => _wear;
    public BigAction StartButton => _start;
    public BigAction PinButton => _pin;
    public BigAction RenameButton => _rename;
    public BigAction MoreButton => _more;
    public BigAction MoreShare => _moreShare;
    public BigAction MoreDelete => _moreDelete;
    public BigAction ShareButton => _shareButton;

    public List<string> Facts
    {
        get
        {
            var words = new List<string>();
            foreach (var fact in _facts)
            {
                if (fact.Slot.ActiveSelf.Value)
                    words.Add(fact.Name.Content.Value + ": " + fact.Value.Content.Value);
            }
            return words;
        }
    }

    public BigAvatarDetail(BigAvatarsPage page, Dashboard dash, Slot host)
    {
        Slot = host;
        _page = page;
        _pane = new BigPane(host);
        var root = _pane.Content;
        var regular = dash.Font.Target;
        var semibold = dash.FontSemibold.Target ?? regular;
        var bold = dash.FontBold.Target ?? semibold;
        var hue = BigAvatarsPage.Hue;

        _artCard = Card(root, "Picture");
        _art = new BigAvatarArt(SettingsUI.Fill(_artCard, "Art", ArtInset, ArtInset, ArtInset, ArtInset), bold, DashTheme.RadiusCard - 2f, 64f);

        _start = Action(dash, root, "Start", "star", BigAvatarLocale.Start, DashTheme.Warning, ToggleStart);
        _pin = Action(dash, root, "Pin", "pin", BigAvatarLocale.Pin, ActionColour.Of(ActionColour.Keep), TogglePin);
        _rename = Action(dash, root, "Rename", "pencil", BigAvatarLocale.Rename, ActionColour.Of(ActionColour.GoHome), Rename);
        _more = Action(dash, root, "More", "more", BigAvatarLocale.More, DashTheme.TextDim, () => { if (!CloseMore()) OpenMore(); });
        _stack = new[] { _start, _pin, _rename, _more };

        _state = Card(root, "State");
        _statePlate = _state.GetComponent<RoundedPanel>()!;
        _stateHead = Line(_state, "Head", bold, 17f, DashTheme.Text, 23f, 24f, 18f, 176f);
        _stateLine = Line(_state, "Line", regular, DashTheme.FontSmall, DashTheme.TextDim, 50f, 34f, 18f, 176f);
        _stateLine.WordWrap.Value = true;
        _stateLine.AutoSizeHorizontal.Value = false;
        _stateLine.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _wear = new BigAction(dash, SettingsUI.Child(_state, "Wear", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-160f, -20f), new float2(-16f, 20f)),
            "avatar", BigAvatarLocale.Wear, hue, BigAction.Look.Main, PressWear, centred: true);

        _about = Card(root, "About");
        Heading(_about, semibold, BigAvatarLocale.About);
        _facts = new (Slot, Text, Text)[4];
        for (int i = 0; i < _facts.Length; i++)
        {
            var slot = SettingsUI.Child(_about, "Fact" + i, new float2(0f, 1f), new float2(1f, 1f),
                new float2(18f, -(40f + (i + 1) * FactHeight)), new float2(-18f, -(40f + i * FactHeight)));
            var name = SettingsUI.Label(slot, "Name", regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
                float2.Zero, new float2(0f, 1f), float2.Zero, new float2(130f, 0f), shrinkToFit: true);
            name.HitTarget.Value = false;
            var value = SettingsUI.Label(slot, "Value", semibold, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(138f, 0f), float2.Zero);
            value.HitTarget.Value = false;
            _facts[i] = (slot, name, value);
        }

        _who = Card(root, "Who");
        Heading(_who, semibold, BigAvatarLocale.WhoHead);
        _whoLine = Line(_who, "Line", semibold, DashTheme.FontBody, DashTheme.Text, 46f, 24f, 18f, 176f);
        _shareButton = new BigAction(dash, SettingsUI.Child(_who, "Share", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-160f, -19f), new float2(-16f, 19f)),
            "friends", BigAvatarLocale.Share, ActionColour.Of(ActionColour.Friends), BigAction.Look.Plain, () => _page.OpenShare(), centred: true);

        _morePanel = SettingsUI.Child(root, "MorePanel", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _morePanel.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        SettingsUI.Panel(_morePanel, DashTheme.Panel, BigPaint.CardRim, DashTheme.RadiusCard);
        _morePanel.AttachComponent<PointerElement>();
        _moreShare = Action(dash, _morePanel, "Share", "friends", BigAvatarLocale.ShareFriend, ActionColour.Of(ActionColour.Friends), () => { CloseMore(); _page.OpenShare(); }, level: 3);
        _moreDelete = Action(dash, _morePanel, "Delete", "trash", BigAvatarLocale.Delete, DashTheme.Negative, AskDelete, BigAction.Look.Danger, level: 3);
        _morePanel.ActiveSelf.Value = false;
    }

    private static Slot Card(Slot parent, string name)
    {
        var slot = SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        return slot;
    }

    private static Text Line(Slot card, string name, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, float size, in color ink,
        float top, float height, float left, float right)
    {
        var text = SettingsUI.Label(card, name, font, size, ink, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(left, -(top + height)), new float2(-right, -top), shrinkToFit: true);
        text.HitTarget.Value = false;
        return text;
    }

    private static void Heading(Slot card, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, in LocaleText words)
        => LocaleTextRegistry.Bind(Line(card, "Heading", font, DashTheme.FontSmall, DashTheme.TextDim, 13f, 20f, 18f, 18f), words);

    private static BigAction Action(Dashboard dash, Slot parent, string name, string icon, in LocaleText word, in color hue, Action press,
        BigAction.Look look = BigAction.Look.Plain, int level = 0)
    {
        var action = new BigAction(dash, SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero), icon, word, hue, look, press);
        if (level > 0)
            action.Slot.GetComponent<DrawBatchRoot>()!.OverlayLevel = level;
        return action;
    }

    public void Show(AvatarShelf.Avatar avatar)
    {
        bool other = avatar.Id != _avatar.Id;
        _avatar = avatar;
        if (_heldHash != avatar.Entry.ThumbnailHash)
        {
            var old = _picture;
            _picture = _page.Pictures.Hold(avatar.Entry);
            _page.Pictures.Drop(old);
            _heldHash = avatar.Entry.ThumbnailHash;
        }
        if (other)
        {
            CloseMore();
            _pane.ToTop();
        }
        bool mine = avatar.From == AvatarShelf.Origin.Mine;
        bool library = avatar.From == AvatarShelf.Origin.Library;
        ListingStyle.SetActive(_rename.Slot, mine || avatar.Entry.IsKeptLink);
        ListingStyle.SetActive(_more.Slot, mine || avatar.Entry.IsLink);
        ListingStyle.SetActive(_moreShare.Slot, mine);
        ListingStyle.SetActive(_shareButton.Slot, mine);
        _moreDelete.Set(mine ? BigAvatarLocale.Delete : BigAvatarLocale.TakeOut, mine ? "trash" : "close");

        _factCount = 0;
        if (avatar.From == AvatarShelf.Origin.Shared && avatar.By.Length > 0)
            Fact(BigAvatarLocale.AboutFrom, avatar.By);
        else if (library)
            Fact(BigAvatarLocale.AboutFrom, BigAvatarLocale.Lumora.Resolve());
        if (avatar.Entry.ModifiedUtc.Year >= 2000)
            Fact(BigAvatarLocale.AboutSaved, BigAvatarsPage.DayWords(avatar.Entry.ModifiedUtc));
        if (avatar.Entry.SizeBytes > 0)
            Fact(BigAvatarLocale.AboutSize, Inventory.FormatBytes(avatar.Entry.SizeBytes));
        if (avatar.Folder.Length > 0)
            Fact(BigAvatarLocale.AboutFolder, avatar.Folder);
        for (int i = _factCount; i < _facts.Length; i++)
            ListingStyle.SetActive(_facts[i].Slot, false);

        ListingStyle.SetActive(_who, mine);
        LocaleTextRegistry.Bind(_whoLine, avatar.Entry.IsPublic ? BigAvatarLocale.Anyone
            : avatar.Entry.ShareCount > 0 ? BigAvatarLocale.YouAnd(avatar.Entry.ShareCount) : BigAvatarLocale.OnlyYou);
        Lay();
        Step();
    }

    private void Fact(in LocaleText name, string value)
    {
        var fact = _facts[_factCount++];
        LocaleTextRegistry.Bind(fact.Name, name);
        ListingStyle.SetText(fact.Value, value);
        ListingStyle.SetActive(fact.Slot, true);
    }

    public void Step()
    {
        if (_avatar.Entry.Id == null)
            return;
        bool worn = AvatarWear.IsWorn(_avatar.Entry);
        bool coming = _page.ComingId == _avatar.Id;
        var refused = worn || coming ? default : AvatarWear.RefusedHere(AvatarWear.FocusedWorld);
        Say(_stateHead, worn ? BigAvatarLocale.WornHead : BigAvatarLocale.WearHead);
        Say(_stateLine, coming ? _page.ComingReport.Words : worn ? BigAvatarLocale.WornLine : refused.IsEmpty ? BigAvatarLocale.WearLine : refused);
        ListingStyle.SetTextColor(_stateLine, refused.IsEmpty ? DashTheme.TextDim : DashTheme.Warning);
        _wear.Set(worn ? BigAvatarLocale.ToControls : coming ? BigAvatarLocale.Working : BigAvatarLocale.Wear, worn ? "settings" : "avatar");
        _wear.SetAvailable(worn || !_page.Coming && refused.IsEmpty);
        var hue = BigAvatarsPage.Hue;
        SettingsUI.SetPaint(_statePlate, worn ? BigPaint.On(hue) : BigPaint.Card, worn ? BigPaint.OnRim(hue) : BigPaint.CardRim);

        bool starts = Favourites.IsFavourite(FavouriteKind.Avatar, _avatar.Entry);
        _start.Set(starts ? BigAvatarLocale.Starts : BigAvatarLocale.Start, starts ? "check" : "star");
        _start.SetAvailable(Favourites.SignedIn);
        bool pinned = QuickPins.Has(QuickPins.Kind.Avatar, _avatar.Id);
        _pin.Set(pinned ? BigAvatarLocale.Unpin : BigAvatarLocale.Pin);
        _rename.SetAvailable(!_busy);
        _more.SetAvailable(!_busy);
        _art.Refresh();
    }

    private static void Say(Text text, in LocaleText words)
    {
        if (text.Content.Value != words.Resolve())
            LocaleTextRegistry.Bind(text, words);
    }

    public bool Look(float seconds) => _art.Look(seconds);

    public void Layout(float width, float height)
    {
        var room = new float2(width, height);
        if (room == _room)
            return;
        _room = room;
        if (_avatar.Entry.Id != null)
            Lay();
    }

    private void Lay()
    {
        if (_room.x <= 1f)
            return;
        _pane.SetHeight(Place(_room.x), _room.y);
        _art.Show(_avatar.Name, _picture, _artShape);
        if (MoreOpen)
            PlaceMore();
    }

    private float Place(float width)
    {
        bool folded = width < FoldUnder;
        int actions = 0;
        foreach (var action in _stack)
            actions += action.Slot.ActiveSelf.Value ? 1 : 0;
        float left = folded ? width : LeftWidth;
        float stack = folded ? MathF.Ceiling(actions / 2f) * (BigAction.Height + Space) - Space : actions * (BigAction.Height + Space) - Space;
        float art = folded ? MathF.Min(260f, width * 0.8f) : MathF.Max(200f, _room.y - stack - Space);
        art = MathF.Min(art, 320f);
        SettingsUI.Place(_artCard, 0f, 0f, left, art);
        _artShape = (left - ArtInset * 2f) / (art - ArtInset * 2f);
        float y = art + Space;
        int at = 0;
        foreach (var action in _stack)
        {
            if (!action.Slot.ActiveSelf.Value)
                continue;
            if (folded)
            {
                float half = (width - Space) * 0.5f;
                SettingsUI.Place(action.Slot, at % 2 * (half + Space), y + at / 2 * (BigAction.Height + Space), half, BigAction.Height);
            }
            else
                SettingsUI.Place(action.Slot, 0f, y + at * (BigAction.Height + Space), left, BigAction.Height);
            at++;
        }
        float foot = y + stack;
        float x = folded ? 0f : LeftWidth + Gap;
        float right = folded ? width : width - LeftWidth - Gap;
        float top = folded ? foot + Gap : 0f;
        SettingsUI.Place(_state, x, top, right, StateHeight);
        top += StateHeight + Gap - 2f;
        float about = 40f + _factCount * FactHeight + 12f;
        SettingsUI.Place(_about, x, top, right, about);
        top += about + Gap - 2f;
        if (_who.ActiveSelf.Value)
        {
            SettingsUI.Place(_who, x, top, right, WhoHeight);
            top += WhoHeight + Gap - 2f;
        }
        return MathF.Max(foot, top - Gap + 2f);
    }

    private void PressWear()
    {
        if (AvatarWear.IsWorn(_avatar.Entry))
            _page.PickList(BigAvatarsPage.List.Worn);
        else
            _page.Wear(_avatar);
    }

    private void ToggleStart()
    {
        var entry = _avatar.Entry;
        if (Favourites.IsFavourite(FavouriteKind.Avatar, entry))
        {
            Favourites.Clear(FavouriteKind.Avatar);
            _page.Notice.Say(BigAvatarLocale.StartCleared(_avatar.Name), BigAvatarNotice.Tone.Good);
        }
        else if (Favourites.Set(FavouriteKind.Avatar, entry))
            _page.Notice.Say(BigAvatarLocale.StartSet(_avatar.Name), BigAvatarNotice.Tone.Good);
        else
            _page.Notice.Say(InventoryScreenLocale.FavouriteSignIn, BigAvatarNotice.Tone.Bad);
        Step();
    }

    private void TogglePin()
    {
        if (QuickPins.Has(QuickPins.Kind.Avatar, _avatar.Id))
        {
            QuickPins.Remove(QuickPins.Kind.Avatar, _avatar.Id);
            _page.Notice.Say(BigAvatarLocale.Unpinned(_avatar.Name), BigAvatarNotice.Tone.Good);
        }
        else if (QuickPins.Add(QuickPins.Kind.Avatar, _avatar.Id, _avatar.Name, PictureOf(_avatar.Entry)))
            _page.Notice.Say(BigAvatarLocale.Pinned(_avatar.Name), BigAvatarNotice.Tone.Good);
        else
            _page.Notice.Say(QuickEditLocale.Full, BigAvatarNotice.Tone.Bad);
        Step();
    }

    private static string? PictureOf(in InventoryEntry entry)
        => string.IsNullOrEmpty(entry.ThumbnailHash) ? null : "lumora:///" + entry.ThumbnailHash;

    private void Rename()
    {
        CloseMore();
        var avatar = _avatar;
        ModalHost.Ask(Slot, BigAvatarLocale.RenameTitle(avatar.Name), default, avatar.Name, typed =>
        {
            if (typed.Trim() == avatar.Name)
                return;
            if (!Inventory.ValidName(typed, out var problem))
            {
                _page.Notice.Say(LocaleText.Plain(problem ?? string.Empty), BigAvatarNotice.Tone.Bad);
                return;
            }
            Run(Inventory.RenameAsync(avatar.Entry, typed));
        }, BigAvatarLocale.RenameHint);
    }

    private void OpenMore()
    {
        // the notice sits right where the list opens
        _page.Notice.Hide();
        ListingStyle.SetActive(_morePanel, true);
        PlaceMore();
    }

    // one column has no room beside the button so it opens over it there
    private void PlaceMore()
    {
        var at = SettingsUI.Rect(_more.Slot);
        float x = at.OffsetMin.Value.x, top = -at.OffsetMax.Value.y, width = at.OffsetMax.Value.x - x;
        int rows = _moreShare.Slot.ActiveSelf.Value ? 2 : 1;
        float height = rows * (BigAction.Height + 6f) + 10f;
        bool beside = _room.x >= FoldUnder;
        if (beside)
            SettingsUI.Place(_morePanel, LeftWidth + Gap, top + BigAction.Height - height, width = 250f, height);
        else
            SettingsUI.Place(_morePanel, x, top - height - 6f, width, height);
        float y = 8f;
        if (rows == 2)
        {
            SettingsUI.Place(_moreShare.Slot, 8f, y, width - 16f, BigAction.Height);
            y += BigAction.Height + 6f;
        }
        SettingsUI.Place(_moreDelete.Slot, 8f, y, width - 16f, BigAction.Height);
    }

    public bool CloseMore()
    {
        if (!MoreOpen)
            return false;
        ListingStyle.SetActive(_morePanel, false);
        return true;
    }

    private void AskDelete()
    {
        CloseMore();
        var avatar = _avatar;
        bool link = avatar.Entry.IsLink;
        ModalHost.Confirm(Slot, link ? BigAvatarLocale.TakeOutTitle(avatar.Name) : BigAvatarLocale.DeleteTitle(avatar.Name),
            link ? BigAvatarLocale.TakeOutText(Inventory.OwnerLabel(avatar.Entry)) : AvatarWear.IsWorn(avatar.Entry) ? BigAvatarLocale.DeleteWorn : BigAvatarLocale.DeleteText,
            link ? BigAvatarLocale.TakeOut : BigAvatarLocale.Delete, () => Run(Inventory.DeleteAsync(avatar.Entry), () =>
            {
                if (Favourites.IsFavourite(FavouriteKind.Avatar, avatar.Entry))
                    Favourites.Clear(FavouriteKind.Avatar);
                QuickPins.Remove(QuickPins.Kind.Avatar, avatar.Id);
            }));
    }

    private void Run(Task<InventoryResult> task, Action? done = null)
    {
        if (_busy || _page.World is not { } ui)
            return;
        _busy = true;
        _page.Notice.Say(BigAvatarLocale.Working, BigAvatarNotice.Tone.Busy);
        Step();
        _ = task.ContinueWith(t =>
        {
            var result = t.Status == TaskStatus.RanToCompletion ? t.Result
                : InventoryResult.Failure(t.Exception?.GetBaseException().Message ?? InventoryScreenLocale.Failed.Resolve());
            ui.RunSynchronously(() =>
            {
                if (_page.IsDestroyed)
                    return;
                _busy = false;
                _page.Notice.Say(LocaleText.Plain(result.Message), result.Ok ? BigAvatarNotice.Tone.Good : BigAvatarNotice.Tone.Bad);
                if (result.Ok)
                {
                    done?.Invoke();
                    AvatarShelf.Want(now: true);
                }
                _page.Refresh();
            });
        });
    }
}
