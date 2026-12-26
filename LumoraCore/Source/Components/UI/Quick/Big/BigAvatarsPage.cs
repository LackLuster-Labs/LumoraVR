// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class BigAvatarsPage : QuickPage
{
    public enum List
    {
        Worn,
        All,
        Shared,
        Library,
    }

    public enum View
    {
        Grid,
        Avatar,
        Share,
        Worn,
    }

    internal static readonly color Hue = ActionColour.Of(ActionColour.Avatar);

    private const float PadSide = 20f;
    private const float PadTop = 16f;
    private const float PadBottom = 14f;
    private const float HeadGap = 12f;
    // seconds before giving up on a picture that never decodes
    private const float LookPatience = 20f;

    private BigSideList _side = null!;
    private Slot _inner = null!;
    private Slot _head = null!;
    private BigTitleRow _title = null!;
    private Slot _shareHead = null!;
    private BigTitleRow _shareTitle = null!;
    private Slot _body = null!;
    private Slot _grid = null!;
    private ListingView _rows = null!;
    private DashScrollbar _bar = null!;
    private RectTransform _rowsRect = null!;
    private readonly ListingItemSource _items = new();
    private BigAvatarGridTemplate _cards = null!;
    private BigEmpty _message = null!;
    private BigAvatarNotice _notice = null!;
    private Market.MarketTrialStrip _trial = null!;
    private BigAvatarDetail? _detail;
    private BigAvatarShare? _share;
    private BigAvatarWorn? _wornView;

    private List _list = List.All;
    private View _view = View.Grid;
    private string? _openId;
    private string _typed = string.Empty;
    private AvatarShelf.Reading? _cutFrom;
    private string _cutKey = string.Empty;
    private Slot? _wornSlot;
    private int _favourites = -1;
    private float2 _laid;
    private bool _looking;
    private float _lookLeft;
    private World? _comingWorld;

    public override LocaleText Title => QuickLocale.Avatars;

    internal BigAvatarPictures Pictures { get; private set; } = null!;

    // the avatar being put on, one at a time
    internal string? ComingId { get; private set; }
    internal bool Coming => ComingId != null;
    internal AvatarWear.Report ComingReport { get; private set; }

    public List ListShown => _list;
    public View ViewShown => _view;
    public string? OpenId => _openId;
    public string MessageShown => _message.Words;
    public Slot MessageButtonSlot => _message.ButtonSlot;
    public int ShownCount { get; private set; }
    internal BigSideList Side => _side;
    internal BigTitleRow Head => _title;
    internal BigTitleRow ShareHead => _shareTitle;
    internal ListingView Rows => _rows;
    internal BigAvatarNotice Notice => _notice;
    internal BigAvatarDetail? Detail => _detail;
    internal BigAvatarShare? ShareView => _share;
    internal BigAvatarWorn? WornView => _wornView;
    internal IReadOnlyList<BigAvatarGridTemplate.Line> Lines => _cards.Lines;

    protected override void Build(Slot root, Dashboard dash)
    {
        Pictures = new BigAvatarPictures(this, root.AddSlot("Pictures"));
        _side = new BigSideList(dash, root, Hue, id => PickList((List)id));
        _side.Add((int)List.Worn, "avatar", BigAvatarLocale.ListWorn);
        _side.Add((int)List.All, "workspace", BigAvatarLocale.ListAll);
        _side.Add((int)List.Shared, "friends", BigAvatarLocale.ListShared);
        _side.Add((int)List.Library, "package", BigAvatarLocale.ListLibrary);
        _side.SetShown((int)List.Library, false);
        _side.Select((int)_list);

        _inner = SettingsUI.Fill(_side.Content, "Inner", PadSide, PadBottom, PadSide, PadTop);
        _head = SettingsUI.Child(_inner, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -40f), float2.Zero);
        _title = new BigTitleRow(dash, _head, () => Back(), BigAvatarLocale.Search, Typed);
        // its own search box because it looks for friends, not avatars
        _shareHead = SettingsUI.Child(_inner, "ShareHead", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -40f), float2.Zero);
        _shareTitle = new BigTitleRow(dash, _shareHead, () => Back(), BigAvatarLocale.ShareSearch, typed => _share?.Find(typed));
        _shareHead.ActiveSelf.Value = false;
        _body = SettingsUI.Fill(_inner, "Body", top: 40f + HeadGap);

        _grid = SettingsUI.Fill(_body, "Grid");
        var viewport = SettingsUI.Fill(_grid, "Rows");
        _rowsRect = SettingsUI.Rect(viewport);
        _cards = new BigAvatarGridTemplate(this, dash);
        var style = new ListingStyle { Font = dash.Font.Target, RowSpacing = BigAvatarGridTemplate.Gap, RowPadding = 0f };
        _rows = ListingView.Attach(viewport, style, new ListingTemplateMapper().Map<BigAvatarGridItem>(_cards), _items);
        viewport.GetComponent<Mask>()!.ShowShape.Value = false;
        _rows.Overscan = 1;
        _rows.Scroll!.RowsActOnRelease.Value = true;
        _bar = BigPane.SlimBar(_grid);
        _bar.Bind(_rows.Scroll, _rowsRect, _rows.ContentSlot!.GetComponent<RectTransform>());

        _message = new BigEmpty(dash, _body, Hue);

        _notice = new BigAvatarNotice(dash, _inner);
        _trial = new Market.MarketTrialStrip(dash, _inner);
        Layout();
    }

    private void Layout()
    {
        var size = SettingsUI.Rect(Slot).ArrangedRect;
        if (size.width <= 1f || size.height <= 1f)
        {
            size.width = QuickMenu.BigWidth;
            size.height = QuickMenu.BigHeight - 114f;
        }
        var at = new float2(size.width, size.height);
        if (at == _laid)
            return;
        _laid = at;
        _side.Layout(at.x, at.y);
        Arrange();
    }

    private BigTitleRow Shown => _view == View.Share ? _shareTitle : _title;

    // under this width the line below a title has no room beside the search box
    private const float TightRoom = 640f;

    private float RoomWide => MathF.Max(120f, _laid.x - (_side.Folded ? 0f : BigSideList.Width + 1f) - PadSide * 2f);

    private float RoomHigh
    {
        get
        {
            float top = _side.Folded ? -SettingsUI.Rect(_side.Content).OffsetMax.Value.y : 0f;
            return MathF.Max(120f, _laid.y - top - PadTop - PadBottom - Shown.Height - HeadGap);
        }
    }

    private void Arrange()
    {
        ListingStyle.SetActive(_head, _view != View.Share);
        ListingStyle.SetActive(_shareHead, _view == View.Share);
        var title = Shown;
        title.Layout(RoomWide);
        SettingsUI.SetOffsets(SettingsUI.Rect(title.Slot), new float2(0f, -title.Height), float2.Zero);
        // a trial being worn says so under the title on every list, so it can't be missed
        float trial = _trial.Shown ? Market.MarketTrialStrip.Height + HeadGap : 0f;
        _trial.Place(title.Height + HeadGap, RoomWide);
        SettingsUI.SetOffsets(SettingsUI.Rect(_body), float2.Zero, new float2(0f, -(title.Height + HeadGap + trial)));
        if (_cards.Fit(RoomWide))
            _cutKey = string.Empty;
        _detail?.Layout(RoomWide, RoomHigh);
        _share?.Layout(RoomWide, RoomHigh);
        _wornView?.Layout(RoomWide, RoomHigh);
        _notice.Layout(RoomWide);
    }

    public void PickList(List list)
    {
        _list = list;
        _openId = null;
        _side.Select((int)list);
        if (_typed.Length > 0)
        {
            _typed = string.Empty;
            _title.Clear();
        }
        _cutKey = string.Empty;
        _rows.ResetToTop();
        Go(list == List.Worn ? View.Worn : View.Grid);
    }

    public void OpenAvatar(string id)
    {
        if (!Built)
            return;
        _openId = id;
        if (_list == List.Worn)
        {
            _list = List.All;
            _side.Select((int)_list);
        }
        Go(View.Avatar);
    }

    internal void OpenShare()
    {
        if (_openId != null)
            Go(View.Share);
    }

    private void Go(View view)
    {
        if (TextInput.Focused is { } field && field.Slot.IsDescendantOf(_inner))
            field.Unfocus();
        _view = view;
        _detail?.CloseMore();
        Refresh();
        if (view == View.Share)
        {
            _shareTitle.Clear();
            _share?.Open();
        }
    }

    protected internal override bool Back()
    {
        switch (_view)
        {
            case View.Share:
                Go(View.Avatar);
                return true;
            case View.Avatar when _detail?.CloseMore() == true:
                return true;
            case View.Avatar:
                _openId = null;
                Go(View.Grid);
                return true;
            case View.Grid when _typed.Length > 0:
                _title.Clear();
                return true;
            default:
                return false;
        }
    }

    internal override void Reselected() => PickList(List.All);

    private void Typed(string value)
    {
        if (value == _typed)
            return;
        _typed = value;
        _rows.ResetToTop();
        Refresh();
    }

    protected override void OnShown()
    {
        Pictures.Forgive();
        AvatarShelf.Want();
        Refresh();
    }

    protected override void OnHidden() => _detail?.CloseMore();

    public override void OnDestroy()
    {
        Pictures?.Clear();
        base.OnDestroy();
    }

    protected override void Poll()
    {
        Layout();
        AvatarShelf.Want();
        // a world that closes mid load never reports back, so end it here - xlinka
        if (Coming && _comingWorld is { } going && (going.IsDestroyed || going.IsDisposed))
            Ended(new AvatarWear.Report(AvatarWear.Step.Refused, InventoryScreenLocale.WorldGone));
        _notice.Step(PollInterval);
        var worn = AvatarWear.WornIn(AvatarWear.FocusedWorld);
        if (!ReferenceEquals(AvatarShelf.Current, _cutFrom) || !ReferenceEquals(worn, _wornSlot) || Favourites.Version != _favourites)
        {
            Refresh();
            return;
        }
        if (_view == View.Avatar)
            _detail?.Step();
        else if (_view == View.Worn)
            _wornView?.Step();
        else if (_view == View.Share)
            _share?.Step();
        else
            _bar.Refresh();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Built && _trial.Step())
            Arrange();
        if (!Built || !_looking)
            return;
        float seconds = World?.Time.WallDelta ?? 0f;
        _lookLeft -= seconds;
        if (_lookLeft <= 0f)
        {
            _looking = false;
            return;
        }
        _looking = Pictures.Busy;
        if (_view == View.Grid)
        {
            foreach (var line in _cards.Lines)
            {
                foreach (var card in line.Cards)
                    _looking |= card.Look(seconds);
            }
        }
        else if (_view == View.Avatar)
            _looking |= _detail?.Look(seconds) == true;
        else if (_view == View.Worn)
            _looking |= _wornView?.Look(seconds) == true;
    }

    internal void LookForPictures()
    {
        _looking = true;
        _lookLeft = LookPatience;
    }

    internal void Refresh()
    {
        if (!Built || _rows == null)
            return;
        var reading = AvatarShelf.Current;
        _cutFrom = reading;
        _wornSlot = AvatarWear.WornIn(AvatarWear.FocusedWorld);
        _favourites = Favourites.Version;
        int mine = 0, shared = 0, library = 0;
        foreach (var avatar in reading.All)
        {
            if (avatar.From == AvatarShelf.Origin.Library) library++;
            else if (avatar.From == AvatarShelf.Origin.Shared) shared++;
            else mine++;
        }
        _side.SetCount((int)List.All, mine + shared);
        _side.SetCount((int)List.Shared, shared);
        _side.SetCount((int)List.Library, library);
        _side.SetShown((int)List.Library, library > 0);
        if (library == 0 && _list == List.Library)
        {
            PickList(List.All);
            return;
        }

        var open = reading.Find(_openId);
        // deleted while its page was open, a null while still Loading just means it isnt in yet
        if (_view is View.Avatar or View.Share && open == null && reading.State is not AvatarShelf.Progress.Loading)
        {
            _openId = null;
            _view = View.Grid;
        }
        switch (_view)
        {
            case View.Avatar when open is { } avatar:
                _title.Set(avatar.Name, string.Empty, back: true, search: false);
                _detail ??= new BigAvatarDetail(this, Dash!, SettingsUI.Fill(_body, "Avatar"));
                Arrange();
                _detail.Show(avatar);
                Only(_detail.Slot);
                break;
            case View.Share when open is { } avatar:
                _shareTitle.Set(BigAvatarLocale.ShareTitle(avatar.Name).Resolve(), RoomWide < TightRoom ? string.Empty : BigAvatarLocale.ShareLine.Resolve(), back: true);
                _share ??= new BigAvatarShare(this, Dash!, SettingsUI.Fill(_body, "Share"));
                Arrange();
                _share.Show(avatar);
                Only(_share.Slot);
                break;
            case View.Avatar or View.Share:
                _title.Set(BigAvatarLocale.ListAll.Resolve(), string.Empty, back: true, search: false);
                Arrange();
                Say(BigAvatarLocale.Loading);
                break;
            case View.Worn:
                _title.Set(BigAvatarLocale.ListWorn.Resolve(), string.Empty, back: false, search: false);
                _wornView ??= new BigAvatarWorn(this, Dash!, SettingsUI.Fill(_body, "Worn"));
                Arrange();
                _wornView.Show();
                Only(_wornView.Slot);
                break;
            default:
                ShowGrid(reading);
                break;
        }
        LookForPictures();
    }

    private void Only(Slot shown)
    {
        ListingStyle.SetActive(_grid, ReferenceEquals(shown, _grid));
        ListingStyle.SetActive(_message.Slot, ReferenceEquals(shown, _message.Slot));
        if (_detail != null)
            ListingStyle.SetActive(_detail.Slot, ReferenceEquals(shown, _detail.Slot));
        if (_share != null)
            ListingStyle.SetActive(_share.Slot, ReferenceEquals(shown, _share.Slot));
        if (_wornView != null)
            ListingStyle.SetActive(_wornView.Slot, ReferenceEquals(shown, _wornView.Slot));
    }

    private void Say(in LocaleText words, string icon = "avatar", LocaleText? button = null, Action? press = null)
    {
        _message.Say(words, icon, button, press);
        Only(_message.Slot);
    }

    private bool InList(in AvatarShelf.Avatar avatar) => _list switch
    {
        List.Shared => avatar.From == AvatarShelf.Origin.Shared,
        List.Library => avatar.From == AvatarShelf.Origin.Library,
        _ => avatar.From != AvatarShelf.Origin.Library,
    };

    private void ShowGrid(AvatarShelf.Reading reading)
    {
        string find = _typed.Trim();
        bool finding = find.Length > 0;
        var shown = new List<AvatarShelf.Avatar>();
        int held = 0;
        // a running trial is no inventory item, it leads the list of your own until it runs out
        if (_list == List.All)
        {
            foreach (var trial in MarketTrial.Live())
            {
                held++;
                if (!finding || trial.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase))
                    shown.Add(TrialRow(trial));
            }
        }
        foreach (var avatar in reading.All)
        {
            if (!InList(avatar))
                continue;
            held++;
            if (!finding || avatar.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase))
                shown.Add(avatar);
        }
        ShownCount = shown.Count;
        var name = _list switch { List.Shared => BigAvatarLocale.ListShared, List.Library => BigAvatarLocale.ListLibrary, _ => BigAvatarLocale.ListAll };
        var line = finding ? BigAvatarLocale.Results(find)
            : held == 0 ? default
            : reading.State == AvatarShelf.Progress.Unreachable ? BigAvatarLocale.Offline
            : reading.State == AvatarShelf.Progress.Loading ? BigAvatarLocale.Loading
            : _list switch { List.Shared => BigAvatarLocale.SharedLine, List.Library => BigAvatarLocale.LibraryLine, _ => BigAvatarLocale.AllLine };
        _title.Set(name.Resolve(), line.IsEmpty || RoomWide < TightRoom ? string.Empty : line.Resolve(), back: false, search: reading.State != AvatarShelf.Progress.SignedOut);
        Arrange();
        if (shown.Count == 0)
        {
            SayNothing(reading.State, finding && held > 0 ? find : null);
            return;
        }
        Only(_grid);
        Cut(shown);
    }

    private void SayNothing(AvatarShelf.Progress state, string? find)
    {
        if (find != null)
            Say(BigAvatarLocale.NoMatch(find), "inspect");
        else if (state == AvatarShelf.Progress.SignedOut)
            Say(BigAvatarLocale.SignedOut, button: QuickLocale.SignIn, press: SignIn);
        else if (state == AvatarShelf.Progress.Loading)
            Say(BigAvatarLocale.Loading);
        else if (state == AvatarShelf.Progress.Unreachable)
            Say(BigAvatarLocale.Offline, "alert", BigAvatarLocale.TryAgain, () => { AvatarShelf.Want(now: true); Say(BigAvatarLocale.Loading); });
        else if (_list == List.Shared)
            Say(BigAvatarLocale.SharedEmpty, "friends");
        else if (_wornSlot != null)
            Say(BigAvatarLocale.Empty, button: BigAvatarLocale.ListWorn, press: () => PickList(List.Worn));
        else
            Say(BigAvatarLocale.Empty);
    }

    // same avatars in the same lines only get a state refresh, so a scrolled list keeps its place
    private void Cut(List<AvatarShelf.Avatar> shown)
    {
        int columns = System.Math.Max(1, _cards.Columns);
        var key = new System.Text.StringBuilder();
        key.Append(columns).Append('x').Append(_cards.CardWidth);
        foreach (var avatar in shown)
            key.Append('|').Append(avatar.Id).Append(avatar.Name).Append(avatar.Entry.ThumbnailHash).Append(avatar.By);
        string cut = key.ToString();
        if (cut == _cutKey)
        {
            foreach (var line in _cards.Lines)
            {
                foreach (var card in line.Cards)
                    card.Refresh();
            }
            return;
        }
        _cutKey = cut;
        _rows.HoldPlace();
        _items.Clear(string.Empty);
        for (int i = 0; i < shown.Count; i += columns)
        {
            var line = new BigAvatarGridItem("line" + i / columns);
            for (int at = i; at < System.Math.Min(shown.Count, i + columns); at++)
                line.Avatars.Add(shown[at]);
            _items.AddRoot(line);
        }
        _rows.Refresh();
        World?.RunInUpdates(2, () => _bar.Refresh());
    }

    internal string LineFor(in AvatarShelf.Avatar avatar) => avatar.From switch
    {
        AvatarShelf.Origin.Library => BigAvatarLocale.From(BigAvatarLocale.Lumora.Resolve()).Resolve(),
        AvatarShelf.Origin.Shared when avatar.By.Length > 0 => BigAvatarLocale.From(avatar.By).Resolve(),
        AvatarShelf.Origin.Trial when avatar.Ends is { } ends => Market.MarketTrialStrip.CardLine(ends),
        _ => SavedWords(avatar.Entry.ModifiedUtc).Resolve(),
    };

    internal static LocaleText SavedWords(DateTime utc)
    {
        if (utc.Year < 2000)
            return default;
        var day = utc.ToLocalTime().Date;
        int days = (DateTime.Now.Date - day).Days;
        return days <= 0 ? BigAvatarLocale.SavedToday : days == 1 ? BigAvatarLocale.SavedYesterday
            : days < 7 ? BigAvatarLocale.SavedDays(days) : BigAvatarLocale.SavedOn(DayWords(utc));
    }

    internal static string DayWords(DateTime utc) => PlayerCulture.Day(utc);

    internal void Wear(AvatarShelf.Avatar avatar)
    {
        if (Coming || World is not { } ui)
            return;
        var refused = AvatarWear.RefusedHere(AvatarWear.FocusedWorld);
        if (!refused.IsEmpty)
        {
            _notice.Say(refused, BigAvatarNotice.Tone.Bad);
            return;
        }
        ComingId = avatar.Id;
        _comingWorld = AvatarWear.FocusedWorld;
        Action<AvatarWear.Report> tell = report =>
        {
            if (IsDestroyed || ComingId != avatar.Id)
                return;
            if (report.Ended)
            {
                Ended(report);
                return;
            }
            ComingReport = report;
            _comingWorld = AvatarWear.FocusedWorld ?? _comingWorld;
            _notice.Say(report.Words, BigAvatarNotice.Tone.Busy, report.Fraction);
            if (_view == View.Avatar)
                _detail?.Step();
        };
        if (avatar.From == AvatarShelf.Origin.Trial)
            MarketTrial.WearAgain(ui, avatar.Id, avatar.Name, tell, avatar.Entry.ThumbnailHash);
        else
            AvatarWear.Start(ui, avatar.Entry, tell);
        Refresh();
    }

    // listed by the listing's id, it never had an inventory row
    private static AvatarShelf.Avatar TrialRow(MarketTrial.Worn trial)
        => new(new InventoryEntry(trial.Listing, trial.Name, InventoryEntryKind.Item, DateTime.UtcNow, 0, 0, Lumora.Core.Inventory.AvatarKind,
            string.Empty, trial.Picture, Lumora.Core.Inventory.Root, null), AvatarShelf.Origin.Trial, Ends: trial.EndsAt);

    private void Ended(AvatarWear.Report report)
    {
        ComingId = null;
        _comingWorld = null;
        ComingReport = report;
        _notice.Say(report.Words, report.Step == AvatarWear.Step.Worn ? BigAvatarNotice.Tone.Good : BigAvatarNotice.Tone.Bad);
        Refresh();
    }

    internal void SignIn()
    {
        var dash = Dash;
        if (dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            dash?.TopBar?.Account?.OpenSignInDialog();
    }
}
