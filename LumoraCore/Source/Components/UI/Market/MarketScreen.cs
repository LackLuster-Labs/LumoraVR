// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the Market window. the big simple menu borrows this same screen for its Market tab, so it lays itself out for both
// a window and the menu. kinds down the side, shelves and results in the middle, an item, a store and the coins each
// on a page of its own - xlinka
[ComponentCategory("Hidden")]
public sealed partial class MarketScreen : WidgetScreen
{
    private const float PadTop = 16f;
    private const float Side = 20f;
    private const float Gap = 12f;
    private const float PollEvery = 0.25f;
    private const double SaidSeconds = 5.0;
    private const float SaidHeight = 34f;
    private const int StoresRow = 8;
    private const int CoinsRow = 9;

    private enum View
    {
        Shelves,
        List,
        Item,
        Store,
        Coins,
        Stores,
    }

    private MarketFeed? _feed;
    private BigSideList? _side;
    private Slot? _content;
    private View _view = View.Shelves;
    private View _before = View.Shelves;
    private string _kind = MarketKinds.Avatar;
    private float2 _laidFor;
    private int _drawn = -1;
    private float _poll;
    private string? _feedFor;

    private Slot? _saidSlot;
    private Text? _saidText;
    private RoundedPanel? _saidPlate;
    private double _saidUntil = -1;

    protected internal override bool ToEdges => true;

    internal MarketFeed Feed => _feed ??= new MarketFeed(this, Slot);
    // what a sheet covers, the whole page right of the kinds
    internal Slot? SheetHome => _content;

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        var root = builder.Current;
        var dash = _dashboard!;
        _side = new BigSideList(dash, root, MarketLook.Hue, PickRow);
        for (int i = 0; i < MarketLook.Kinds.Length; i++)
            _side.Add(i, MarketLook.IconOf(MarketLook.Kinds[i]), MarketLook.Many(MarketLook.Kinds[i]));
        _side.Add(StoresRow, "market", MarketLocale.Stores);
        _side.Add(CoinsRow, "coin", MarketLocale.CoinName);
        _side.AddButton("market", MarketLocale.MyStore, MarketLook.Hue, () => OpenMine(), loud: true);
        _content = _side.Content;

        BuildBrowse(dash, _content);
        BuildItem(dash, _content);
        BuildStore(dash, _content);
        BuildCoins(dash, _content);
        BuildSheets(root);

        _saidSlot = SettingsUI.Child(root, "Said", new float2(0.5f, 0f), new float2(0.5f, 0f), float2.Zero, float2.Zero);
        _saidSlot.OrderOffset.Value = 50;
        _saidSlot.AttachComponent<DrawBatchRoot>();
        _saidPlate = SettingsUI.Panel(_saidSlot, DashTheme.SurfaceHover, BigPaint.CardRim, DashTheme.RadiusControl);
        _saidText = SettingsUI.FillLabel(_saidSlot, "Words", SemiboldFont, DashTheme.FontSmall, DashTheme.Text).Shrinks();
        _saidText.HitTarget.Value = false;
        _saidSlot.ActiveSelf.Value = false;

        Wallet.BalanceChanged += OnBalance;
        Enter(View.Shelves);
    }

    public override void OnDestroy()
    {
        Wallet.BalanceChanged -= OnBalance;
        base.OnDestroy();
    }

    private void OnBalance() => World?.RunSynchronously(() => _drawn = -1);

    protected override void OnShow()
    {
        base.OnShow();
        // what was read belongs to whoever was signed in, owned marks and all
        string? who = Engine.Current?.CDNClient?.AccountUserId;
        if (who != _feedFor)
        {
            _feedFor = who;
            Feed.Clear();
        }
        _ = Wallet.RefreshAsync();
        _drawn = -1;
        _laidFor = default;
    }

    private void PickRow(int row)
    {
        if (row == CoinsRow)
        {
            OpenCoins();
            return;
        }
        if (row == StoresRow)
        {
            OpenStores();
            return;
        }
        string kind = MarketLook.Kinds[System.Math.Clamp(row, 0, MarketLook.Kinds.Length - 1)];
        bool same = kind == _kind && _view == View.Shelves && !Searching;
        _kind = kind;
        ClearSearch();
        _list = null;
        Enter(View.Shelves);
        if (same)
            _shelfPane?.ToTop();
    }

    public void OpenCoins()
    {
        if (_view != View.Coins)
            _before = _view;
        Enter(View.Coins);
    }

    public void OpenKind(string kind)
    {
        _kind = kind;
        ClearSearch();
        Enter(View.Shelves);
    }

    // going anywhere in the market puts an open sheet away first
    private void Enter(View view)
    {
        PutSheetsAway();
        _itemFromMine = false;
        _view = view;
        ShowView();
    }

    // a sheet covers the page, so whatever it covers stays put away until it closes
    private void ShowView()
    {
        var view = _view;
        bool page = !SheetUp;
        ListingStyle.SetActive(_browseView!, page && view is View.Shelves or View.List or View.Stores);
        ListingStyle.SetActive(_itemView!, page && view == View.Item);
        ListingStyle.SetActive(_storeView!, page && view == View.Store);
        ListingStyle.SetActive(_coinsView!, page && view == View.Coins);
        _side?.Select(!page ? -1 : view == View.Coins ? CoinsRow : view is View.Stores or View.Store || view == View.List && AtSearch ? StoresRow
            : Array.IndexOf(MarketLook.Kinds, view == View.Item && _item != null ? _item.Kind : _kind));
        _drawn = -1;
        _laidFor = default;
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    // back arrow, Escape or a pads Back. false = nothing left to step out of
    public bool Back()
    {
        if (SheetUp)
            return CloseSheet();
        if (_view == View.Item && _itemFromMine)
        {
            _itemFromMine = false;
            OpenMine();
            return true;
        }
        switch (_view)
        {
            case View.Item:
            case View.Store:
            case View.Coins:
                Enter(_before == _view ? View.Shelves : _before);
                return true;
            case View.List:
                _list = null;
                Enter(View.Shelves);
                return true;
        }
        if (!Searching)
            return false;
        ClearSearch();
        return true;
    }

    public void Redraw() => _drawn = -1;

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (ContentSlot == null || !Slot.IsActive || World == null)
            return;
        TickSheets();
        // a rect that was never laid out reports 100 by 100, dont lay the page out with that
        if (RectTransform?.ArrangedRect is { width: > 101f } rect && (rect.width != _laidFor.x || rect.height != _laidFor.y))
        {
            _laidFor = new float2(rect.width, rect.height);
            Lay();
        }
        if (_saidUntil > 0 && World.Time.TotalTime > _saidUntil)
        {
            _saidUntil = -1;
            ListingStyle.SetActive(_saidSlot!, false);
        }
        _poll += World.Time.WallDelta;
        if (_poll < PollEvery)
            return;
        _poll = 0f;
        Poll();
    }

    private void Lay()
    {
        if (_side == null || _laidFor.x <= 1f)
            return;
        _side.Layout(_laidFor.x, _laidFor.y);
        var offsets = SettingsUI.Rect(_side.Content);
        float width = _laidFor.x - offsets.OffsetMin.Value.x - Side * 2f;
        float height = _laidFor.y + offsets.OffsetMax.Value.y;
        switch (_view)
        {
            case View.Item:
                LayItem(width, height);
                break;
            case View.Store:
                LayStore(width, height);
                break;
            case View.Coins:
                LayCoins(width, height);
                break;
            default:
                LayBrowse(width, height);
                break;
        }
        LaySaid();
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private void Poll()
    {
        var feed = Feed;
        bool changed = feed.Version != _drawn;
        if (changed)
            _drawn = feed.Version;
        switch (_view)
        {
            case View.Item:
                PollItem(feed, changed);
                break;
            case View.Store:
                PollStore(feed, changed);
                break;
            case View.Coins:
                PollCoins(changed);
                break;
            default:
                PollBrowse(feed, changed);
                break;
        }
    }

    internal void Say(string words, bool warn = false)
    {
        if (_saidSlot == null || World == null)
            return;
        ListingStyle.SetText(_saidText!, words);
        ListingStyle.SetTextColor(_saidText!, warn ? DashTheme.Warning : DashTheme.Text);
        SettingsUI.SetPaint(_saidPlate!, DashTheme.SurfaceHover, warn ? BigPaint.SoftRim(DashTheme.Warning) : BigPaint.CardRim);
        ListingStyle.SetActive(_saidSlot, true);
        _saidUntil = World.Time.TotalTime + SaidSeconds;
        LaySaid();
    }

    private void LaySaid()
    {
        if (_saidSlot == null || _side == null)
            return;
        float left = _side.Folded ? 0f : BigSideList.Width;
        float width = MathF.Min(520f, MathF.Max(200f, _laidFor.x - left - Side * 2f));
        float middle = left * 0.5f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_saidSlot), new float2(middle - width * 0.5f, 18f), new float2(middle + width * 0.5f, 18f + SaidHeight));
    }

    // a simple dash has no windows, its big menu's Market tab is this same screen
    internal static void Open(Dashboard? dash, Action<MarketScreen>? then = null)
    {
        if (dash is { Simple: true, Quick: { } menu })
        {
            menu.OpenBig(QuickMenu.BigTab.Market);
            if (QuickActions.Screen<MarketScreen>(dash) is { } screen)
                then?.Invoke(screen);
            return;
        }
        QuickActions.Open(dash, then);
    }

    private void SignIn()
    {
        if (_dashboard?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            _dashboard?.TopBar?.Account?.OpenSignInDialog();
    }
}
