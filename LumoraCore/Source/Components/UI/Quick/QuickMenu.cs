// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the simple dash, a small and a big menu in the same place with only one up at a time
// this file has the small one and what both share, QuickMenu.Big.cs has the big one - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class QuickMenu : UIComponent
{
    public const float SmallWidth = 500f;
    public const float SmallHeight = 588f;
    public const float Pad = 18f;
    private const float TitleHeight = 24f;
    // the body reaches this far past the page on either side so a badge on a tiles corner isnt cut off
    private const float Spill = 8f;
    internal const float PanelRadius = DashTheme.RadiusPanel + 2f;
    private const float TabGap = 4f;
    private const float PollInterval = 0.5f;

    // heights of the fixed bands, a panel short on height uses the tight set so the page gets the rest
    private readonly record struct Bands(float Head, float Tabs, float Foot, float TitleTop, float TitleGap);

    private static readonly Bands SmallBands = new(60f, 62f, 64f, 14f, 10f);
    private static readonly Bands SmallTight = new(50f, 52f, 46f, 8f, 6f);
    private const float TightUnder = 520f;

    // the dash's own Home colour, the desk wears it in the big dash
    public static readonly color HomeHue = ActionColour.Of(ActionColour.Workspace);

    public enum Tab
    {
        Home,
        Friends,
        Alerts,
        Here,
        Camera,
        Settings,
    }

    public enum Page
    {
        Home,
        Friends,
        Alerts,
        Here,
        Camera,
        Settings,
        Safety,
        Nameplates,
    }

    private const int PageCount = 8;

    private Dashboard? _dash;
    private Slot? _small;
    private RectTransform? _smallRect;
    private Slot? _body;
    private RectTransform? _bodyRect;
    private RectTransform? _pageHostRect;
    private Slot? _pageHost;
    private RectTransform? _headRect;
    private RectTransform? _footRect;
    private Text? _title;
    private RectTransform? _titleRect;
    private Slot? _back;
    private Slot? _footRest;
    private Slot? _footEdit;
    private QuickButton? _startOver;
    private QuickButton? _editButton;
    private QuickButton? _bigButton;
    private TabBar? _tabs;
    private Bands _bands = SmallBands;
    private readonly QuickPage?[] _pages = new QuickPage?[PageCount];
    private QuickWorldFeed? _worldFeed;
    private Page _page = Page.Home;
    // where Back goes from a page that is not a tab, the page it was opened from
    private readonly Dictionary<Page, Page> _backTo = new();
    private float2 _laidCanvas;
    private float _laidContent = -1f;
    private float _shift;
    private float _poll = PollInterval;
    private bool _built;

    public Dashboard? Dash => _dash;
    public Page Current => _page;
    public Tab CurrentTab => TabOf(_page);
    public QuickPage? PageOf(Page page) => _pages[(int)page];
    public Slot? PanelSlot => _small;
    public Slot? BackSlot => _back;
    public string TitleShown => _title?.Content.Value ?? string.Empty;
    public IReadOnlyList<Slot> TabSlots => _tabs?.Slots ?? Array.Empty<Slot>();
    public int TabBadge(Tab tab) => _tabs?.BadgeOf((int)tab) ?? 0;

    public event Action<Page>? PageChanged;

    // shared by every page that shows worlds, its pictures stay loaded as long as the menu lives
    internal QuickWorldFeed WorldFeed => _worldFeed ??= new QuickWorldFeed(Slot);

    // how far left of the middle the small panel stands, set by the add panel to make room for itself
    internal float PanelShift
    {
        get => _shift;
        set
        {
            if (_shift == value)
                return;
            _shift = value;
            if (_built)
                Layout();
        }
    }

    internal float2 PanelSize { get; private set; } = new(SmallWidth, SmallHeight);

    // rect of whichever menu is up, canvas units from the middle of the dash
    internal Rect Bounds
    {
        get
        {
            var size = BigOpen ? BigSize : PanelSize;
            return new Rect(size.x * -0.5f - (BigOpen ? 0f : _shift), size.y * -0.5f, size.x, size.y);
        }
    }

    internal void Bind(Dashboard dash)
    {
        _dash = dash;
        var rect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        // flat but still a layer, so its popovers stay on it and the dash's modals still draw above
        Slot.AttachComponent<StackLayer>();
        BuildSmall(dash);
        BuildBig(dash);
        BuildStatusPopover(dash);
        BuildSheets(dash);
        LocaleManager.Changed += OnLocaleChanged;
        _built = true;
        Layout();
        ShowPage(Page.Home);
        Refresh();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_built || _dash == null || World == null)
            return;
        if (_dash.FaceSize != _laidCanvas || !BigOpen && (PageOf(_page)?.ContentHeight ?? 0f) != _laidContent)
            Layout();
        if (_carded is ExitScreen exit && exit.Tall != _cardTall)
            LaySheets(_laidCanvas);
        StepGuest();
        _poll += World.Time.WallDelta;
        if (_poll < PollInterval)
            return;
        _poll = 0f;
        Refresh();
    }

    public override void OnDestroy()
    {
        LocaleManager.Changed -= OnLocaleChanged;
        _smallHead?.Face.Clear();
        _bigHead?.Face.Clear();
        base.OnDestroy();
    }

    private void OnLocaleChanged()
    {
        if (IsDestroyed)
            return;
        _statusShown = null;
        Refresh();
    }

    public void ShowTab(Tab tab) => ShowPage(tab switch
    {
        Tab.Friends => Page.Friends,
        Tab.Alerts => Page.Alerts,
        Tab.Here => Page.Here,
        Tab.Camera => Page.Camera,
        Tab.Settings => Page.Settings,
        _ => Page.Home,
    });

    public void ShowPage(Page page) => Show(page, forward: true);

    private void Show(Page page, bool forward)
    {
        CloseOver();
        if (forward && IsSub(page) && page != _page)
            _backTo[page] = _page;
        bool again = !BigOpen && page == _page && _pages[(int)page] is { Built: true } same && same.Slot.ActiveSelf.Value;
        _page = page;
        for (int i = 0; i < _pages.Length; i++)
        {
            if (i != (int)page)
                _pages[i]?.Hide();
        }
        SwapTo(big: false);
        var shown = _pages[(int)page];
        if (again)
            shown?.Reselected();
        else
            shown?.Show();
        PaintTitle();
        if (!again && _scroll != null)
        {
            _scroll.StopScrolling();
            _scroll.NormalizedPosition = float2.Zero;
        }
        Layout();
        _tabs?.Select((int)CurrentTab);
        PaintFooter();
        PageChanged?.Invoke(page);
    }

    private void PaintTitle()
    {
        if (_title == null || _pages[(int)_page] is not { } shown)
            return;
        if (_title.Content.Value != shown.Title.Resolve())
            LocaleTextRegistry.Bind(_title, shown.Title);
        bool sub = IsSub(_page);
        if (_back != null)
            ListingStyle.SetActive(_back, sub);
        LayTitle();
    }

    // pages that are not a tab, they get a back arrow to where they were opened from
    private static bool IsSub(Page page) => page is Page.Safety or Page.Nameplates;

    public void Back()
    {
        if (BigOpen)
        {
            if (_guest != null)
                CloseGuest();
            else
                BigPageOf(BigCurrent)?.Back();
            return;
        }
        if (PageOf(_page)?.Back() == true)
            return;
        Show(_backTo.TryGetValue(_page, out var back) ? back : Page.Home, forward: false);
    }

    // Escape or a pads Back. closes whatever is on top first, false = nothing left to step out of and the dash closes
    internal bool StepBack()
    {
        // an open dialog has to be answered first
        if (!_built || _dash?.Slot.GetComponent<ModalHost>() is { IsOpen: true })
            return false;
        if (StatusOpen || AlertsOpen || CardOpen)
        {
            CloseOver();
            return true;
        }
        if (BigOpen)
        {
            if (_guest == null)
                return BigPageOf(BigCurrent)?.Back() == true;
            CloseGuest();
            return true;
        }
        if (PageOf(_page)?.Back() == true)
            return true;
        if (!IsSub(_page))
            return false;
        Back();
        return true;
    }

    // call when the dash closes, next time it opens on the small menus first page
    public void Reset()
    {
        if (!_built)
            return;
        CloseOver();
        _backTo.Clear();
        _bigSeen = false;
        if (BigOpen)
        {
            HideBigPages();
            DropGuest();
        }
        else
        {
            PageOf(_page)?.Hide();
        }
        ShowPage(Page.Home);
    }

    // call when the dash opens, refreshes before its first frame is drawn
    internal void Wake()
    {
        if (!_built)
            return;
        if (BigOpen)
        {
            if (_guest != null)
                _guest.ShowScreen();
            else
                BigPageOf(BigCurrent)?.Show();
        }
        else
        {
            PageOf(_page)?.Show();
        }
        _poll = 0f;
        Refresh();
    }

    private static Tab TabOf(Page page) => page switch
    {
        Page.Friends => Tab.Friends,
        Page.Alerts => Tab.Alerts,
        Page.Here => Tab.Here,
        Page.Camera => Tab.Camera,
        Page.Settings => Tab.Settings,
        _ => Tab.Home,
    };

    internal void OnDashPress(Slot? slot)
    {
        if (StatusOpen && !(Within(slot, _statusPopover) || Within(slot, _smallHead?.Profile) || Within(slot, _bigHead?.Profile)))
            SetStatusOpen(false);
        if (AlertsOpen && !(Within(slot, _alerts) || Within(slot, _alertsButton?.Slot)))
            SetAlertsOpen(false);
        foreach (var page in _pages)
            (page as QuickHomePage)?.OnDashPress(slot);
    }

    internal static bool Within(Slot? slot, Slot? scope)
        => slot != null && scope != null && (ReferenceEquals(slot, scope) || slot.IsDescendantOf(scope));

    private IAssetProvider<FontSet>? Semibold => _dash?.FontSemibold.Target ?? _dash?.Font.Target;
    private IAssetProvider<FontSet>? Bold => _dash?.FontBold.Target ?? Semibold;

    private static readonly float2 TopLeft = new(0f, 1f);
    private static readonly float2 TopRight = new(1f, 1f);
    private static readonly float2 BottomRight = new(1f, 0f);
    private static readonly float2 Middle = new(0.5f, 0.5f);

    private Slot BuildPanel(string name)
    {
        var panel = SettingsUI.Child(Slot, name, Middle, Middle, float2.Zero, float2.Zero);
        panel.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(panel, DashTheme.Panel, BigPaint.CardRim, PanelRadius);
        // swallows presses the controls miss, nothing under the menu gets one
        panel.AttachComponent<PointerElement>();
        return panel;
    }

    private void BuildSmall(Dashboard dash)
    {
        _small = BuildPanel("Panel");
        _smallRect = SettingsUI.Rect(_small);

        var foot = SettingsUI.Child(_small, "Footer", float2.Zero, BottomRight, float2.Zero, float2.Zero);
        _footRect = SettingsUI.Rect(foot);
        BuildFooter(dash, foot);

        _tabs = new TabBar(dash, _small, 6, stacked: true, index => ShowTab((Tab)index));
        _tabs.Add("home", HomeHue, QuickLocale.TabHome);
        _tabs.Add("friends", ActionColour.Of(ActionColour.Friends), QuickLocale.TabFriends);
        _tabs.Add("bell", ActionColour.Of(ActionColour.Alerts), QuickLocale.TabAlerts);
        _tabs.Add("location", ActionColour.Of(ActionColour.Session), QuickLocale.TabHere);
        _tabs.Add("camera", ActionColour.Of(ActionColour.Camera), QuickLocale.TabCamera);
        _tabs.Add("settings", ActionColour.Of(ActionColour.Settings), QuickLocale.TabSettings);

        var head = SettingsUI.Child(_small, "Header", TopLeft, TopRight, float2.Zero, float2.Zero);
        _headRect = SettingsUI.Rect(head);
        Rule(head, top: false);
        BuildSmallHead(dash, head);

        _title = SettingsUI.Label(_small, "Title", Bold, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            TopLeft, TopRight, float2.Zero, float2.Zero).Shrinks();
        _title.HitTarget.Value = false;
        _titleRect = SettingsUI.Rect(_title.Slot);
        _back = BackButton(dash, _small, Back);
        _back.ActiveSelf.Value = false;

        _body = SettingsUI.Child(_small, "Body", float2.Zero, float2.One, float2.Zero, float2.Zero);
        _bodyRect = SettingsUI.Rect(_body);
        _body.AttachComponent<Mask>();
        var scroll = _body.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _pageHost = SettingsUI.Child(_body, "Pages", TopLeft, TopRight, float2.Zero, float2.Zero);
        _pageHostRect = SettingsUI.Rect(_pageHost);
        if (Canvas.ScrollRenderOffset)
            _pageHost.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        scroll.Content.Target = _pageHostRect;
        _scroll = scroll;
        _bar = DashScrollbar.OnRightEdge(_small, 4f, 0f, 0f, 0.5f);
        _barRect = SettingsUI.Rect(_small.FindChild("Scrollbar", recursive: false)!);
        _barRect.Slot.ActiveSelf.Value = false;
        _bar.Bind(scroll, _bodyRect, _pageHostRect);
        AddPage<QuickHomePage>(Page.Home);
        AddPage<QuickSocialPage>(Page.Friends);
        AddPage<QuickAlertsPage>(Page.Alerts);
        AddPage<QuickHerePage>(Page.Here);
        AddPage<QuickCameraPage>(Page.Camera);
        AddPage<QuickSettingsPage>(Page.Settings);
        AddPage<QuickSafetyPage>(Page.Safety);
        AddPage<QuickNameplatesPage>(Page.Nameplates);
        if (HomePage is { } home)
            home.EditingChanged += OnEditingChanged;
    }

    private ScrollRect? _scroll;
    private DashScrollbar? _bar;
    private RectTransform? _barRect;

    private void AddPage<T>(Page page) where T : QuickPage, new()
    {
        var slot = SettingsUI.Fill(_pageHost!, page.ToString());
        var component = slot.AttachComponent<T>();
        component.Bind(this);
        slot.ActiveSelf.Value = false;
        _pages[(int)page] = component;
    }

    private static void Rule(Slot band, bool top)
    {
        var rule = SettingsUI.Child(band, "Rule", new float2(0f, top ? 1f : 0f), new float2(1f, top ? 1f : 0f),
            new float2(1f, top ? -1f : 0f), new float2(-1f, top ? 0f : 1f));
        var image = rule.AttachComponent<Image>();
        image.Tint.Value = BigPaint.Rule;
        image.HitTarget.Value = false;
    }

    internal static Slot BackButton(Dashboard dash, Slot parent, Action press)
    {
        var slot = SettingsUI.Child(parent, "Back", TopLeft, TopLeft, float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        var glyph = SettingsUI.Child(slot, "Glyph", Middle, Middle, new float2(-7f, -7f), new float2(7f, 7f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider("back");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.Text;
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Tip.Value = QuickLocale.Back.Resolve();
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, DashTheme.Surface);
        return slot;
    }

    private void BuildFooter(Dashboard dash, Slot foot)
    {
        _footRest = QuickCentre.Row(foot, "Rest", 8f, Helio.UI.Layout.MainAxisAlignment.Start, Pad, Pad);
        QuickButton.InRow(dash, _footRest, "Quit", "exit", QuickLocale.Exit, QuickButton.Look.Danger, () => QuickActions.Exit(_dash));
        _editButton = QuickButton.InRow(dash, _footRest, "Edit", "pencil", QuickLocale.Edit, QuickButton.Look.Plain, StartEditing);
        Spring(_footRest);
        _modeButton = QuickButton.InRow(dash, _footRest, "ToAdvanced", "workspace", QuickLocale.ToAdvanced, QuickButton.Look.Plain,
            () => EngineSettings.UiMode = EngineSettings.InterfaceMode.Advanced);

        _footEdit = QuickCentre.Row(foot, "Editing", 8f, Helio.UI.Layout.MainAxisAlignment.Start, Pad, Pad);
        _startOver = QuickButton.InRow(dash, _footEdit, "StartOver", "undo", QuickLocale.StartOver, QuickButton.Look.Quiet,
            () => HomePage?.StartOver());
        Spring(_footEdit);
        QuickButton.InRow(dash, _footEdit, "Done", "check", QuickLocale.Done, QuickButton.Look.Accent, () => HomePage?.SetEditing(false));
        _footEdit.ActiveSelf.Value = false;
    }

    private QuickButton? _modeButton;

    public Slot? ModeSlot => _modeButton?.Slot;
    public Slot? QuitSlot => _footRest?.FindChild("Quit", recursive: false);
    public Slot? EditSlot => _editButton?.Slot;
    public Slot? BigMenuSlot => _bigButton?.Slot;

    private static Slot Spring(Slot row)
    {
        var slot = row.AddSlot("Spring");
        slot.AttachComponent<RectTransform>();
        var size = slot.AttachComponent<Helio.UI.Layout.LayoutElement>();
        size.FlexibleWidth.Value = 1f;
        size.PreferredHeight.Value = 1f;
        return slot;
    }

    private QuickHomePage? HomePage => PageOf(Page.Home) as QuickHomePage;

    internal void StartEditing()
    {
        if (BigOpen || _page != Page.Home)
            ShowPage(Page.Home);
        HomePage?.SetEditing(true);
    }

    private void OnEditingChanged()
    {
        PaintTitle();
        PaintFooter();
    }

    private void PaintFooter()
    {
        if (_footRest == null || _footEdit == null)
            return;
        bool editing = _page == Page.Home && HomePage?.Editing == true;
        ListingStyle.SetActive(_footRest, !editing);
        ListingStyle.SetActive(_footEdit, editing);
        if (editing)
            _startOver?.SetAvailable(HomePage!.CanStartOver);
    }

    private void Layout()
    {
        if (_dash == null || _smallRect == null)
            return;
        var canvas = _dash.FaceSize;
        _laidCanvas = canvas;
        float rim = _dash.FaceRim * 2f;
        var room = new float2(MathF.Max(320f, canvas.x - rim), MathF.Max(240f, canvas.y - rim));
        var size = new float2(MathF.Min(SmallWidth, room.x), MathF.Min(SmallHeight, room.y));
        PanelSize = size;
        SettingsUI.SetOffsets(_smallRect, size * -0.5f - new float2(_shift, 0f), size * 0.5f - new float2(_shift, 0f));
        _bands = size.y < TightUnder ? SmallTight : SmallBands;
        SettingsUI.SetOffsets(_headRect!, new float2(0f, -_bands.Head), float2.Zero);
        SettingsUI.SetOffsets(_footRect!, float2.Zero, new float2(0f, _bands.Foot));
        _tabs!.Place(_bands.Foot, _bands.Tabs, 14f, 5f, 0f);
        LayTitle();
        // the back arrow of a sub page is taller than the title, so 4 units more
        float top = _bands.Head + _bands.TitleTop + TitleHeight + _bands.TitleGap + (IsSub(_page) ? 4f : 0f);
        SettingsUI.SetOffsets(_bodyRect!, new float2(Pad - Spill, _bands.Foot + _bands.Tabs), new float2(Spill - Pad, -top));
        _laidContent = PageOf(_page)?.ContentHeight ?? 0f;
        float body = size.y - top - _bands.Foot - _bands.Tabs;
        if (_barRect != null)
            SettingsUI.SetOffsets(_barRect, new float2(-13f, _bands.Foot + _bands.Tabs + 8f), new float2(-4f, -top));
        World?.RunInUpdates(2, () => _bar?.Refresh());
        SettingsUI.SetOffsets(_pageHostRect!, new float2(Spill, -MathF.Max(body, _laidContent)), new float2(-Spill, 0f));
        LayBig(canvas, room);
        LayStatus();
        LaySheets(canvas);
    }

    private void LayTitle()
    {
        if (_titleRect == null || _back == null)
            return;
        bool sub = IsSub(_page);
        float top = _bands.Head + _bands.TitleTop;
        SettingsUI.SetOffsets(_titleRect, new float2(sub ? Pad + 42f : Pad, -(top + TitleHeight)), new float2(-Pad, -top));
        SettingsUI.SetOffsets(SettingsUI.Rect(_back), new float2(Pad, -(top + TitleHeight + 4f)), new float2(Pad + 32f, -(top - 4f)));
    }

    public void Refresh()
    {
        if (!_built)
            return;
        RefreshHeads();
        int alerts = SocialBadge();
        _tabs?.SetBadge((int)Tab.Alerts, alerts);
        _bigTabs?.SetBadge((int)BigTab.Social, alerts);
        _alertsButton?.SetText(alerts > 99 ? "99+" : alerts.ToString());
        PaintTitle();
        PaintFooter();
        _bar?.Refresh();
    }

    private static readonly List<User> UsersScratch = new();

    internal static int PeopleIn(World world)
    {
        UsersScratch.Clear();
        world.GetAllUsers(UsersScratch);
        int count = 0;
        foreach (var user in UsersScratch)
        {
            if (user != null && !user.IsDestroyed)
                count++;
        }
        UsersScratch.Clear();
        return count;
    }

    // unread messages and requests waiting on you, the same count the big dash puts on its friends plate
    internal static int SocialBadge()
    {
        var social = Engine.Current?.Social;
        if (social == null || !social.IsReady)
            return 0;
        int count = social.UnreadTotal;
        foreach (var request in social.Requests)
        {
            if (request.Incoming)
                count++;
        }
        return count + Lumora.Core.Social.JoinAskDesk.Current.Waiting;
    }
}
