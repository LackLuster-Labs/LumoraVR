// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a screen of the big dash moves out of its window into an area here and goes back with the big dash,
// so there is only ever one of it and it keeps what it had open - xlinka
public sealed partial class QuickMenu
{
    private const float GuestHead = 48f;
    private const float GuestInset = 6f;

    private sealed class Seat
    {
        public DashboardScreen Screen = null!;
        public DashWindow Window = null!;
    }

    private readonly List<Seat> _seats = new();
    private DashboardScreen? _guest;
    private bool _guestFromSmall;
    private Page _guestPage;
    private BigTab _guestTab;
    private Slot? _guestBack;
    private Slot? _guestSlot;
    private Slot? _guestArea;
    private Text? _guestTitle;

    public DashboardScreen? Guest => _guest;
    public Slot? GuestBackSlot => _guestSlot?.FindChild("Back", recursive: false);

    // the dash feeds its keys to this one, the last screen shown wins
    internal DashboardScreen? KeyTarget
    {
        get
        {
            for (int i = _seats.Count - 1; i >= 0; i--)
            {
                var screen = _seats[i].Screen;
                if (!screen.IsDestroyed && screen.Slot.IsActive)
                    return screen;
            }
            return null;
        }
    }

    // null when the dash has no T, area has to be active already
    // call Unhost when that place goes away, it only hides the screen and leaves it where it is
    internal T? Host<T>(Slot area) where T : DashboardScreen
    {
        var screen = QuickActions.Screen<T>(_dash);
        return screen != null && Host(screen, area) ? screen : null;
    }

    internal bool Host(DashboardScreen screen, Slot area)
    {
        var workspace = _dash?.Workspace;
        var window = _dash?.WindowOf(screen);
        if (workspace == null || window == null || screen.IsDestroyed)
            return false;
        if (!ReferenceEquals(screen.Slot.Parent, area))
        {
            workspace.Lend(window);
            Canvas.Move(screen.Slot, area);
        }
        _seats.RemoveAll(s => ReferenceEquals(s.Screen, screen));
        _seats.Add(new Seat { Screen = screen, Window = window });
        screen.ShowScreen();
        return true;
    }

    internal void Unhost(DashboardScreen? screen)
    {
        if (screen is { IsDestroyed: false } && screen.Slot.ActiveSelf.Value)
            screen.HideScreen();
    }

    internal void ReturnScreens()
    {
        CloseOver();
        if (BigOpen)
            HideBigPages();
        DropGuest();
        foreach (var seat in _seats)
        {
            if (seat.Screen.IsDestroyed || seat.Window.IsDestroyed || seat.Window.Body == null)
                continue;
            Unhost(seat.Screen);
            if (!ReferenceEquals(seat.Screen.Slot.Parent, seat.Window.Body))
                Canvas.Move(seat.Screen.Slot, seat.Window.Body);
        }
        _seats.Clear();
    }

    internal void Present(DashboardScreen screen)
    {
        if (screen is HomeScreen)
        {
            CloseOver();
            return;
        }
        if (screen is ExitScreen)
        {
            ShowCard(screen);
            return;
        }
        bool up = !screen.IsDestroyed && screen.Slot.IsActive && _seats.Exists(s => ReferenceEquals(s.Screen, screen));
        if (up)
        {
            CloseOver();
            return;
        }
        switch (screen)
        {
            case InventoryScreen:
                OpenBig(BigTab.Inventory);
                return;
            case MarketScreen:
                OpenBig(BigTab.Market);
                return;
            case GroupsScreen:
                OpenBig(BigTab.Groups);
                return;
            case SettingsScreen:
                OpenBig(BigTab.Settings);
                return;
            case PeopleScreen or ProfileScreen:
                ShowGuest(screen, BigTab.Social);
                return;
            case WorldsScreen or SessionScreen:
                ShowGuest(screen, BigTab.Worlds);
                return;
            default:
                ShowGuest(screen, BigOpen ? BigCurrent : BigTab.Home);
                return;
        }
    }

    private void ShowGuest(DashboardScreen screen, BigTab tab)
    {
        if (!_built || _guestArea == null && !BuildGuest())
            return;
        CloseOver();
        bool fromSmall = !BigOpen;
        if (_guest == null)
        {
            _guestFromSmall = fromSmall;
            _guestPage = _page;
            _guestTab = BigCurrent;
        }
        DropGuest();
        EnterBig(tab);
        HideBigPages();
        _guest = screen;
        ListingStyle.SetActive(_guestSlot!, true);
        Host(screen, _guestArea!);
        // worlds sheets bring a back arrow and title of their own
        bool bare = screen is WorldsScreen;
        ListingStyle.SetActive(_guestBack!, !bare);
        ListingStyle.SetActive(_guestTitle!.Slot, !bare);
        SettingsUI.SetOffsets(SettingsUI.Rect(_guestArea!), new float2(GuestInset, GuestInset), new float2(-GuestInset, bare ? -GuestInset : -GuestHead));
        if (!bare)
            ListingStyle.SetText(_guestTitle, screen is SessionScreen ? QuickLocale.WorldInfo.Resolve()
                : _dash?.WindowOf(screen)?.Label ?? screen.Label.Value);
        _guestWatch = 0;
        BigChanged?.Invoke(tab);
    }

    private bool BuildGuest()
    {
        if (_bigBody == null || _dash == null)
            return false;
        _guestSlot = SettingsUI.Fill(_bigBody, "Guest");
        _guestSlot.ActiveSelf.Value = false;
        _guestBack = BackButton(_dash, _guestSlot, CloseGuest);
        SettingsUI.SetOffsets(SettingsUI.Rect(_guestBack), new float2(16f, -(GuestHead - 6f)), new float2(48f, -10f));
        _guestTitle = SettingsUI.Label(_guestSlot, "Title", Bold, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            TopLeft, TopRight, new float2(60f, -(GuestHead - 6f)), new float2(-16f, -10f)).Shrinks();
        _guestTitle.HitTarget.Value = false;
        _guestArea = SettingsUI.Fill(_guestSlot, "Screen", GuestInset, GuestInset, GuestInset, GuestHead);
        _guestArea.AttachComponent<Mask>();
        return true;
    }

    private void DropGuest()
    {
        if (_guest == null)
            return;
        Unhost(_guest);
        _guest = null;
        if (_guestSlot != null)
            ListingStyle.SetActive(_guestSlot, false);
    }

    public void CloseGuest()
    {
        if (_guest == null)
            return;
        bool small = _guestFromSmall;
        DropGuest();
        if (small)
            ShowPage(_guestPage);
        else
            OpenBig(_guestTab);
    }

    private int _guestWatch;

    // the worlds screen is only ever a guest for one of its sheets, backing out of that lands on a list
    // the big menu already has those so the guest closes too - xlinka
    private void StepGuest()
    {
        if (_guest is not WorldsScreen { Browsing: true } worlds)
        {
            _guestWatch = 0;
            return;
        }
        // give the caller two steps to open the sheet it came for
        if (++_guestWatch > 2)
        {
            if (!worlds.ListsMine)
            {
                CloseGuest();
                return;
            }
            OpenBig(BigTab.Worlds);
            (BigPageOf(BigTab.Worlds) as BigWorldsPage)?.ShowMineAnew();
        }
    }

    private Slot? _dim;
    private Slot? _card;
    private Slot? _cardArea;
    private DashboardScreen? _carded;
    private float _cardTall;
    private Slot? _alerts;
    private QuickPage? _alertsPage;
    private const float CardWidth = 632f;
    private const float CardMargin = 16f;
    private const float AlertsWidth = 400f;
    private const float AlertsHeight = 460f;
    private const float AlertsHead = 40f;

    public bool CardOpen => _carded != null;
    public Slot? CardSlot => _card;
    public Slot? CardCloseSlot => _card?.FindChild("Close", recursive: false);
    public bool AlertsOpen => _alerts is { IsDestroyed: false } slot && slot.ActiveSelf.Value;
    public Slot? AlertsPanel => _alerts;

    private void BuildSheets(Dashboard dash)
    {
        _dim = SettingsUI.Child(Slot, "Dim", Middle, Middle, float2.Zero, float2.Zero);
        _dim.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        SettingsUI.Panel(_dim, DashTheme.ModalScrim, color.Transparent, PanelRadius);
        _dim.AttachComponent<Button>().Clicked += (_, _) => CloseOver();
        _dim.ActiveSelf.Value = false;

        _alerts = Sheet(dash, "AlertsList");
        var title = SettingsUI.Label(_alerts, "Title", Bold, 16f, DashTheme.Text, TextHorizontalAlignment.Left,
            TopLeft, TopRight, new float2(16f, -(AlertsHead - 4f)), new float2(-16f, -10f)).Shrinks();
        title.HitTarget.Value = false;
        LocaleTextRegistry.Bind(title, QuickLocale.TabAlerts);
        var page = SettingsUI.Fill(_alerts, "Page", 12f, 12f, 12f, AlertsHead);
        _alertsPage = page.AttachComponent<QuickAlertsPage>();
        _alertsPage.Bind(this);

        _card = Sheet(dash, "Card");
        _cardArea = SettingsUI.Fill(_card, "Screen");
        _cardArea.AttachComponent<Mask>();
        var close = SettingsUI.Child(_card, "Close", TopRight, TopRight, new float2(-(CardMargin + 40f), -(CardMargin + 40f)),
            new float2(-(CardMargin + 8f), -(CardMargin + 8f)));
        close.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(close, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        var glyph = SettingsUI.Child(close, "Glyph", Middle, Middle, new float2(-6.5f, -6.5f), new float2(6.5f, 6.5f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider("close");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.TextDim;
        var button = close.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Tip.Value = QuickLocale.Close.Resolve();
        button.Clicked += (_, _) => CloseOver();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, DashTheme.Surface);
    }

    private Slot Sheet(Dashboard dash, string name)
    {
        var slot = SettingsUI.Child(Slot, name, Middle, Middle, float2.Zero, float2.Zero);
        slot.OrderOffset.Value = 100;
        slot.AttachComponent<StackLayer>().Lift.Value = DashWorkspace.LiftStep;
        slot.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(slot, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        plate.Material.Target = dash.BackingMaterial!;
        slot.AttachComponent<PointerElement>();
        slot.ActiveSelf.Value = false;
        return slot;
    }

    private void ShowCard(DashboardScreen screen)
    {
        if (!_built || _card == null || _cardArea == null || ReferenceEquals(_carded, screen))
            return;
        CloseOver();
        _carded = screen;
        ListingStyle.SetActive(_dim!, true);
        ListingStyle.SetActive(_card, true);
        _dash?.SetStackHeight(1);
        Host(screen, _cardArea);
        LaySheets(_laidCanvas);
    }

    public void SetAlertsOpen(bool open)
    {
        if (_alerts == null || _alertsPage == null || AlertsOpen == open || open && !BigOpen)
            return;
        if (!open)
        {
            _alertsPage.Hide();
            ListingStyle.SetActive(_alerts, false);
            _dash?.SetStackHeight(_carded != null ? 1 : 0);
            return;
        }
        CloseOver();
        ListingStyle.SetActive(_alerts, true);
        _dash?.SetStackHeight(1);
        _alertsPage.Show();
    }

    private void CloseOver()
    {
        SetStatusOpen(false);
        SetAlertsOpen(false);
        if (_carded == null)
            return;
        Unhost(_carded);
        _carded = null;
        ListingStyle.SetActive(_dim!, false);
        ListingStyle.SetActive(_card!, false);
        _dash?.SetStackHeight(0);
    }

    private void LaySheets(in float2 canvas)
    {
        if (_dim == null || _card == null || _alerts == null)
            return;
        var menu = Bounds;
        SettingsUI.SetOffsets(SettingsUI.Rect(_dim), new float2(menu.x, menu.y), new float2(menu.xMax, menu.yMax));
        _cardTall = (_carded as ExitScreen)?.Tall ?? 0f;
        var card = new float2(MathF.Min(CardWidth, canvas.x - Dashboard.Outer * 2f),
            MathF.Min(_cardTall + CardMargin * 2f, canvas.y - Dashboard.Outer * 2f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_card), card * -0.5f, card * 0.5f);
        float right = BigSize.x * 0.5f - 18f;
        float top = BigSize.y * 0.5f - _bigBands.Head + 6f;
        float height = MathF.Min(AlertsHeight, BigSize.y - _bigBands.Head - 12f);
        float width = MathF.Min(AlertsWidth + 24f, BigSize.x - 36f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_alerts), new float2(right - width, top - height), new float2(right, top));
    }

    // nothing is drawn around the menu, so nothing there may take a hit either

    // canvas units from the middle
    internal bool Covers(in float2 point)
    {
        if (HitsPart(Slot, point))
            return true;
        // dialogs and app sheets hang off the dash itself, not off the menu
        return _dash != null && HitsPart(_dash.FaceSlot, point, Slot, _dash.ScreenHostSlot, _dash.DeskSlot);
    }

    private static bool HitsPart(Slot parent, in float2 point, Slot? notA = null, Slot? notB = null, Slot? notC = null)
    {
        foreach (var child in parent.Children)
        {
            if (!child.ActiveSelf.Value || ReferenceEquals(child, notA) || ReferenceEquals(child, notB) || ReferenceEquals(child, notC))
                continue;
            var rect = child.GetComponent<RectTransform>();
            if (rect == null || !rect.ArrangedRect.Contains(point))
                continue;
            // an empty container spans the whole dash, only whats inside it counts - xlinka
            if (child.GetComponent<Graphic>() == null && child.GetComponent<PointerElement>() == null && child.GetComponent<PointerBlocker>() == null)
            {
                if (HitsPart(child, point))
                    return true;
                continue;
            }
            return true;
        }
        return false;
    }
}
