// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the simple dash. one panel in the middle of the dash canvas, the big dash's screens open over it as filled windows
// and it comes back when the last one closes - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickMenu : UIComponent
{
    public const float DesignWidth = 880f;
    public const float DesignHeight = 648f;
    public const float Pad = 24f;
    public const float HeaderHeight = 76f;
    private const float TitleTop = 86f;
    private const float TitleHeight = 38f;
    private const float BodyTop = 132f;
    private const float BodyBottom = 124f;
    // what every page is laid out for, the panel's design height less its header and tabs
    public const float BodyHeight = DesignHeight - BodyTop - BodyBottom;
    private const float TabsBottom = 52f;
    private const float TabsHeight = 56f;
    private const float LinkBottom = 12f;
    private const float LinkHeight = 30f;
    private const float Disc = 52f;
    private const float DiscRing = 2f;
    private const float StatusDot = 10f;
    private const float CloseSize = 40f;
    private const float ClockWidth = 66f;
    private const float PeopleWidth = 62f;
    private const float SessionWidth = 220f;
    private const float StatusRow = 38f;
    private const float StatusMenuWidth = 190f;
    private const float PollInterval = 0.5f;

    // the dash's own Home colour, the desk wears it in the big dash
    public static readonly color HomeHue = new(0.94f, 0.81f, 0f, 1f);

    private static readonly string[] StatusModesOffered =
    {
        Lumora.Nexus.Cloud.Cdn.StatusModes.Online, Lumora.Nexus.Cloud.Cdn.StatusModes.Away,
        Lumora.Nexus.Cloud.Cdn.StatusModes.Busy, Lumora.Nexus.Cloud.Cdn.StatusModes.Invisible,
    };

    public enum Tab
    {
        Home,
        Social,
        Here,
        Camera,
        Settings,
    }

    public enum Page
    {
        Home,
        Social,
        Here,
        Camera,
        Settings,
        Safety,
        Nameplates,
        Worlds,
        World,
    }

    private sealed class TabButton
    {
        public Tab Tab;
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Image Glyph = null!;
        public Text Label = null!;
        public color Hue;
        public bool Hovered;
        public int Badge;
        public Slot? BadgeSlot;
        public Text? BadgeText;
    }

    private Dashboard? _dash;
    private Slot? _panel;
    private RectTransform? _panelRect;
    private Slot? _body;
    private Slot? _pageHost;
    private RectTransform? _pageHostRect;
    private Text? _title;
    private Slot? _back;
    private Text? _name;
    private Text? _statusWord;
    private RoundedPanel? _statusDot;
    private RoundedPanel? _profilePlate;
    private PeopleOwnFace? _face;
    private Text? _session;
    private Text? _people;
    private Text? _clock;
    private Text? _fps;
    private Slot? _statusPopover;
    private readonly List<(string Mode, RoundedPanel Plate, Text Name, Slot Check)> _statusRows = new();
    private readonly QuickPage?[] _pages = new QuickPage?[9];
    private QuickWorldFeed? _worldFeed;
    private readonly List<TabButton> _tabs = new();
    private Page _page = Page.Home;
    // where Back goes from a page that is not a tab, the page it was opened from
    private readonly Dictionary<Page, Page> _backTo = new();
    private float2 _laidCanvas;
    private float _poll = PollInterval;
    private bool _covered;
    private bool _built;
    private bool _profileHovered;
    private string? _statusShown;

    public Dashboard? Dash => _dash;
    public Page Current => _page;
    public Tab CurrentTab => TabOf(_page);
    public QuickPage? PageOf(Page page) => _pages[(int)page];
    public Slot? PanelSlot => _panel;
    public bool Shown => _panel != null && !_panel.IsDestroyed && _panel.ActiveSelf.Value && Slot.IsActive;
    public bool StatusOpen => _statusPopover != null && !_statusPopover.IsDestroyed && _statusPopover.ActiveSelf.Value;
    public string TitleShown => _title?.Content.Value ?? string.Empty;
    public string SessionShown => _session?.Content.Value ?? string.Empty;
    public string PeopleShown => _people?.Content.Value ?? string.Empty;
    public string NameShown => _name?.Content.Value ?? string.Empty;
    public string FpsShown => _fps?.Content.Value ?? string.Empty;
    public Slot? ProfileSlot => _profilePlate?.Slot;
    public Slot? BackSlot => _back;

    public IReadOnlyList<Slot> TabSlots
    {
        get
        {
            var slots = new List<Slot>(_tabs.Count);
            foreach (var tab in _tabs)
                slots.Add(tab.Slot);
            return slots;
        }
    }

    public event Action<Page>? PageChanged;

    // one feed for the browser and the world page, its pictures live as long as the menu
    internal QuickWorldFeed WorldFeed => _worldFeed ??= new QuickWorldFeed(Slot);

    internal void OpenWorld(QuickWorldEntry entry)
    {
        (PageOf(Page.World) as QuickWorldPage)?.Open(entry);
        ShowPage(Page.World);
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
        Build(dash);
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
        if (_dash.Size.Value != _laidCanvas)
            Layout();
        bool covered = AnyWindowOpen();
        if (covered != _covered)
        {
            _covered = covered;
            if (covered)
                SetStatusOpen(false);
            ListingStyle.SetActive(_panel!, !covered);
        }
        _poll += World.Time.WallDelta;
        if (_poll < PollInterval)
            return;
        _poll = 0f;
        Refresh();
    }

    public override void OnDestroy()
    {
        LocaleManager.Changed -= OnLocaleChanged;
        _face?.Clear();
        base.OnDestroy();
    }

    private bool AnyWindowOpen()
    {
        var workspace = _dash?.Workspace;
        if (workspace == null)
            return false;
        foreach (var window in workspace.Windows)
        {
            if (window.State == DashWindow.WindowState.Open)
                return true;
        }
        return false;
    }

    public void ShowTab(Tab tab) => ShowPage(tab switch
    {
        Tab.Social => Page.Social,
        Tab.Here => Page.Here,
        Tab.Camera => Page.Camera,
        Tab.Settings => Page.Settings,
        _ => Page.Home,
    });

    public void ShowPage(Page page) => Show(page, forward: true);

    private void Show(Page page, bool forward)
    {
        SetStatusOpen(false);
        if (forward && IsSub(page) && page != _page)
            _backTo[page] = _page;
        _page = page;
        for (int i = 0; i < _pages.Length; i++)
        {
            if (i != (int)page)
                _pages[i]?.Hide();
        }
        var shown = _pages[(int)page];
        shown?.Show();
        if (_title != null && shown != null)
            LocaleTextRegistry.Bind(_title, shown.Title);
        bool sub = IsSub(page);
        if (_back != null)
            ListingStyle.SetActive(_back, sub);
        if (_title != null)
            SettingsUI.SetOffsets(SettingsUI.Rect(_title.Slot), new float2(sub ? Pad + 46f : Pad, -(TitleTop + TitleHeight)),
                new float2(-Pad, -TitleTop));
        PaintTabs();
        PageChanged?.Invoke(page);
    }

    // pages that are not a tab, they get a back arrow to where they were opened from
    private static bool IsSub(Page page) => page is Page.Safety or Page.Nameplates or Page.Worlds or Page.World;

    public void Back() => Show(_backTo.TryGetValue(_page, out var back) ? back : Page.Home, forward: false);

    public void Reset()
    {
        if (!_built)
            return;
        _backTo.Clear();
        ShowPage(Page.Home);
    }

    private static Tab TabOf(Page page) => page switch
    {
        Page.Social => Tab.Social,
        Page.Here => Tab.Here,
        Page.Camera => Tab.Camera,
        Page.Settings => Tab.Settings,
        _ => Tab.Home,
    };

    internal void OnDashPress(Slot? slot)
    {
        if (StatusOpen && !(Within(slot, _statusPopover) || Within(slot, _profilePlate?.Slot)))
            SetStatusOpen(false);
        foreach (var page in _pages)
            (page as QuickHomePage)?.OnDashPress(slot);
    }

    internal static bool Within(Slot? slot, Slot? scope)
        => slot != null && scope != null && (ReferenceEquals(slot, scope) || slot.IsDescendantOf(scope));

    private void Build(Dashboard dash)
    {
        var font = dash.Font.Target;
        var semibold = dash.FontSemibold.Target ?? font;
        var bold = dash.FontBold.Target ?? semibold;

        _panel = SettingsUI.Child(Slot, "Panel", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-DesignWidth * 0.5f, -DesignHeight * 0.5f), new float2(DesignWidth * 0.5f, DesignHeight * 0.5f));
        _panelRect = SettingsUI.Rect(_panel);
        _panel.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(_panel, DashTheme.GlassWindow, DashTheme.OutlineStrong, DashTheme.RadiusPanel + 6f);
        plate.OutlineThickness.Value = DashTheme.OutlineWidth;
        // swallows presses the controls miss, nothing under the menu gets one
        _panel.AttachComponent<PointerElement>();

        BuildHeader(dash, font, semibold, bold);

        var rule = SettingsUI.Child(_panel, "HeaderRule", new float2(0f, 1f), new float2(1f, 1f),
            new float2(0f, -HeaderHeight - 1f), new float2(0f, -HeaderHeight));
        rule.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;

        _title = SettingsUI.Label(_panel, "Title", bold, DashTheme.FontDisplay - 2f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(TitleTop + TitleHeight)), new float2(-Pad, -TitleTop));
        _title.HitTarget.Value = false;
        QuickCentre.Ink(_title);
        BuildBack(dash);

        // a big ui size leaves less dash than the page needs, the body scrolls then instead of running under the tabs
        _body = SettingsUI.Child(_panel, "Body", float2.Zero, float2.One, new float2(Pad, BodyBottom), new float2(-Pad, -BodyTop));
        _body.AttachComponent<Mask>();
        var scroll = _body.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _pageHost = SettingsUI.Child(_body, "Pages", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -BodyHeight), float2.Zero);
        _pageHostRect = SettingsUI.Rect(_pageHost);
        if (Canvas.ScrollRenderOffset)
            _pageHost.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        scroll.Content.Target = _pageHostRect;
        AddPage<QuickHomePage>(Page.Home);
        AddPage<QuickSocialPage>(Page.Social);
        AddPage<QuickHerePage>(Page.Here);
        AddPage<QuickCameraPage>(Page.Camera);
        AddPage<QuickSettingsPage>(Page.Settings);
        AddPage<QuickSafetyPage>(Page.Safety);
        AddPage<QuickNameplatesPage>(Page.Nameplates);
        AddPage<QuickWorldsPage>(Page.Worlds);
        AddPage<QuickWorldPage>(Page.World);

        var tabsRule = SettingsUI.Child(_panel, "TabsRule", float2.Zero, new float2(1f, 0f),
            new float2(Pad, TabsBottom + TabsHeight + 9f), new float2(-Pad, TabsBottom + TabsHeight + 10f));
        tabsRule.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;
        BuildTabs(dash, semibold);
        BuildLinks(dash, semibold);
        _statusPopover = BuildStatusPopover(dash, font);
    }

    private void AddPage<T>(Page page) where T : QuickPage, new()
    {
        var slot = SettingsUI.Fill(_pageHost!, page.ToString());
        var component = slot.AttachComponent<T>();
        component.Bind(this);
        slot.ActiveSelf.Value = false;
        _pages[(int)page] = component;
    }

    private void BuildHeader(Dashboard dash, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font,
        Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? semibold, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? bold)
    {
        float right = Pad - 4f;
        var close = SettingsUI.Child(_panel!, "Close", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(right + CloseSize), -(HeaderHeight + CloseSize) * 0.5f), new float2(-right, -(HeaderHeight - CloseSize) * 0.5f));
        close.AttachComponent<DrawBatchRoot>();
        var closePlate = SettingsUI.Panel(close, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var closeGlyph = Glyph(close, dash, "close", DashTheme.TextDim, 18f);
        var closeButton = close.AttachComponent<RoundedButton>();
        closeButton.CornerRadius.Value = DashTheme.RadiusControl;
        closeButton.Tip.Value = QuickLocale.Close.Resolve();
        closeButton.Clicked += (_, _) => QuickActions.CloseDash();
        closeButton.HoverEntered += _ => { SettingsUI.SetFill(closePlate, DashTheme.Negative.WithAlpha(0.16f)); SettingsUI.SetTint(closeGlyph, DashTheme.Negative); };
        closeButton.HoverExited += _ => { SettingsUI.SetFill(closePlate, color.Transparent); SettingsUI.SetTint(closeGlyph, DashTheme.TextDim); };
        right += CloseSize + 14f;

        var time = SettingsUI.Child(_panel!, "Time", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(right + ClockWidth), -HeaderHeight), new float2(-right, 0f));
        var timeLines = QuickCentre.Column(time, "Lines", 4f);
        _clock = QuickCentre.Word(timeLines, "Clock", semibold, DashTheme.FontHeading, DashTheme.TextDim);
        _fps = QuickCentre.Shrink(QuickCentre.Word(timeLines, "Fps", semibold, DashTheme.FontLabel, DashTheme.TextMuted));
        right += ClockWidth + 10f;
        Rule(dash, right);
        right += 12f;

        var people = SettingsUI.Child(_panel!, "People", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(right + PeopleWidth), -HeaderHeight), new float2(-right, 0f));
        var peopleRow = QuickCentre.Row(people, "Group", 8f);
        QuickCentre.Glyph(peopleRow, dash, "Glyph", "avatar", 18f, DashTheme.TextDim);
        _people = QuickCentre.Word(peopleRow, "Count", semibold, DashTheme.FontHeading, DashTheme.Text);
        var peopleButton = people.AttachComponent<Button>();
        peopleButton.Tip.Value = QuickLocale.PeopleTip.Resolve();
        peopleButton.Clicked += (_, _) => ShowTab(Tab.Here);
        right += PeopleWidth;

        var session = SettingsUI.Child(_panel!, "Session", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(right + SessionWidth), -HeaderHeight), new float2(-right, 0f));
        _session = QuickCentre.Ink(SettingsUI.Label(session, "Name", bold, DashTheme.FontHeading + 1f, DashTheme.Text, TextHorizontalAlignment.Right,
            float2.Zero, float2.One, float2.Zero, new float2(-8f, 0f), shrinkToFit: true));
        _session.HitTarget.Value = false;
        session.AttachComponent<Button>().Clicked += (_, _) => ShowTab(Tab.Here);
        right += SessionWidth + 12f;
        Rule(dash, right);

        float profileRight = right + 16f;
        var profile = SettingsUI.Child(_panel!, "Profile", new float2(0f, 1f), new float2(1f, 1f),
            new float2(Pad - 8f, -HeaderHeight + 8f), new float2(-profileRight, -8f));
        profile.AttachComponent<DrawBatchRoot>();
        _profilePlate = SettingsUI.Panel(profile, color.Transparent, color.Transparent, DashTheme.RadiusCard);
        var disc = SettingsUI.Child(profile, "Disc", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(8f, -Disc * 0.5f), new float2(8f + Disc, Disc * 0.5f));
        SettingsUI.Panel(disc, DashTheme.Field.WithAlpha(0.8f), DashTheme.OutlineStrong, Disc * 0.5f);
        var standIn = SettingsUI.Child(disc, "Glyph", float2.Zero, float2.One, new float2(11f, 11f), new float2(-11f, -11f));
        var standInImage = standIn.AttachComponent<Image>();
        standInImage.Texture.Target = dash.IconProvider("avatar");
        standInImage.PreserveAspect.Value = true;
        standInImage.HitTarget.Value = false;
        standInImage.Tint.Value = DashTheme.GlyphInk(ActionColour.Of(ActionColour.Profile));
        _face = new PeopleOwnFace(disc, standIn, semibold, Disc, DiscRing, 20f);
        var dot = SettingsUI.Child(disc, "Dot", new float2(1f, 0f), new float2(1f, 0f),
            new float2(-StatusDot - 1f, 1f), new float2(1f, StatusDot + 3f));
        _statusDot = SettingsUI.Panel(dot, DashTheme.TextMuted, DashTheme.Panel, (StatusDot + 2f) * 0.5f);
        _statusDot.OutlineThickness.Value = 2f;

        float textLeft = 8f + Disc + 14f;
        var lines = QuickCentre.Column(profile, "Lines", 6f, textLeft, 8f);
        _name = QuickCentre.Shrink(QuickCentre.Word(lines, "Name", bold, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left));
        var statusLine = QuickCentre.Strip(lines, "Status", 8f);
        var lineDot = QuickCentre.Box(statusLine, "Dot", 9f, 9f);
        var lineDotPanel = SettingsUI.Panel(lineDot, DashTheme.TextMuted, color.Transparent, 4.5f);
        _statusWord = QuickCentre.Word(statusLine, "Word", semibold, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left);
        _lineDot = lineDotPanel;

        var profileButton = profile.AttachComponent<RoundedButton>();
        profileButton.CornerRadius.Value = DashTheme.RadiusCard;
        profileButton.Clicked += (_, _) => PressProfile();
        profileButton.HoverEntered += _ => { _profileHovered = true; PaintProfile(); };
        profileButton.HoverExited += _ => { _profileHovered = false; PaintProfile(); };
    }

    private RoundedPanel? _lineDot;

    private void Rule(Dashboard dash, float right)
    {
        var rule = SettingsUI.Child(_panel!, "Rule", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-right - 1f, -HeaderHeight + 22f), new float2(-right, -22f));
        rule.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;
    }

    private static Image Glyph(Slot parent, Dashboard dash, string icon, in color tint, float size)
    {
        var slot = SettingsUI.Child(parent, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-size * 0.5f, -size * 0.5f), new float2(size * 0.5f, size * 0.5f));
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = tint;
        return image;
    }

    private void BuildBack(Dashboard dash)
    {
        _back = SettingsUI.Child(_panel!, "Back", new float2(0f, 1f), new float2(0f, 1f),
            new float2(Pad - 4f, -(TitleTop + TitleHeight)), new float2(Pad - 4f + TitleHeight, -TitleTop));
        _back.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(_back, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusControl);
        var glyph = Glyph(_back, dash, "back", DashTheme.Text, 18f);
        var button = _back.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Tip.Value = QuickLocale.Back.Resolve();
        button.Clicked += (_, _) => Back();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.GlassCardHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, DashTheme.GlassCard);
        _back.ActiveSelf.Value = false;
    }

    private void BuildTabs(Dashboard dash, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? semibold)
    {
        var bar = SettingsUI.Child(_panel!, "Tabs", float2.Zero, new float2(1f, 0f), new float2(Pad, TabsBottom), new float2(-Pad, TabsBottom + TabsHeight));
        SettingsUI.Panel(bar, DashTheme.GlassCard.WithAlpha(0.35f), DashTheme.Outline, DashTheme.RadiusCard);
        AddTab(dash, bar, semibold, Tab.Home, "home", HomeHue, QuickLocale.TabHome);
        AddTab(dash, bar, semibold, Tab.Social, "groups", ActionColour.Of(ActionColour.Friends), QuickLocale.TabSocial);
        AddTab(dash, bar, semibold, Tab.Here, "location", ActionColour.Of(ActionColour.Session), QuickLocale.TabHere);
        AddTab(dash, bar, semibold, Tab.Camera, "camera", ActionColour.Of(ActionColour.Camera), QuickLocale.TabCamera);
        AddTab(dash, bar, semibold, Tab.Settings, "settings", ActionColour.Of(ActionColour.Settings), QuickLocale.TabSettings);
    }

    private void AddTab(Dashboard dash, Slot bar, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, Tab tab,
        string icon, in color hue, in LocaleText label)
    {
        const int count = 5;
        int i = (int)tab;
        var slot = SettingsUI.Child(bar, tab.ToString(), new float2((float)i / count, 0f), new float2((float)(i + 1) / count, 1f),
            new float2(4f, 4f), new float2(-4f, -4f));
        slot.AttachComponent<DrawBatchRoot>();
        var entry = new TabButton { Tab = tab, Slot = slot, Hue = hue };
        entry.Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusControl + 2f);
        // glyph and word centred together by the row, the word re-measures when its font lands
        var group = QuickCentre.Row(slot, "Group", 8f, left: 6f, right: 6f);
        entry.Glyph = QuickCentre.Glyph(group, dash, "Glyph", icon, 22f, hue);
        entry.Label = QuickCentre.Word(group, "Label", font, DashTheme.FontHeading, DashTheme.TextDim);
        LocaleTextRegistry.Bind(entry.Label, label);
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl + 2f;
        button.Clicked += (_, _) => ShowTab(tab);
        button.HoverEntered += _ => { entry.Hovered = true; PaintTab(entry); };
        button.HoverExited += _ => { entry.Hovered = false; PaintTab(entry); };
        _tabs.Add(entry);
        PaintTab(entry);
    }

    private void PaintTabs()
    {
        foreach (var tab in _tabs)
            PaintTab(tab);
    }

    private void PaintTab(TabButton tab)
    {
        if (tab.Plate.IsDestroyed)
            return;
        bool on = tab.Tab == CurrentTab;
        var fill = on ? tab.Hue.WithAlpha(tab.Hovered ? 0.3f : 0.22f) : tab.Hovered ? DashTheme.GlassCardHover : color.Transparent;
        var outline = on ? tab.Hue.WithAlpha(0.75f) : color.Transparent;
        SettingsUI.SetPaint(tab.Plate, fill, outline, 1.5f);
        var ink = on ? tab.Hue : tab.Hovered ? DashTheme.Text : DashTheme.TextDim;
        SettingsUI.SetTint(tab.Glyph, on ? tab.Hue : DashTheme.GlyphInk(tab.Hue));
        ListingStyle.SetTextColor(tab.Label, ink);
    }

    private void SetTabBadge(Tab tab, int count)
    {
        var entry = _tabs.Find(t => t.Tab == tab);
        if (entry == null || entry.Badge == count || _dash == null)
            return;
        entry.Badge = count;
        if (count <= 0)
        {
            if (entry.BadgeSlot != null)
                ListingStyle.SetActive(entry.BadgeSlot, false);
            return;
        }
        if (entry.BadgeSlot == null)
        {
            // rides the glyph's corner wherever the row puts it
            entry.BadgeSlot = SettingsUI.Child(entry.Glyph.Slot, "Badge", new float2(1f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            SettingsUI.Panel(entry.BadgeSlot, DashTheme.Negative, color.Transparent, 9f);
            entry.BadgeText = SettingsUI.FillLabel(entry.BadgeSlot, "Count", _dash.FontSemibold.Target ?? _dash.Font.Target, 11f, DashTheme.OnAccent);
            entry.BadgeText.HitTarget.Value = false;
        }
        string text = count > 99 ? "99+" : count.ToString();
        float width = MathF.Max(18f, 7f * text.Length + 9f);
        SettingsUI.SetOffsets(SettingsUI.Rect(entry.BadgeSlot), new float2(-7f, -6f), new float2(-7f + width, 12f));
        ListingStyle.SetText(entry.BadgeText!, text);
        ListingStyle.SetActive(entry.BadgeSlot, true);
    }

    public int TabBadge(Tab tab) => _tabs.Find(t => t.Tab == tab)?.Badge ?? 0;

    private void BuildLinks(Dashboard dash, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? semibold)
    {
        var advanced = SettingsUI.Child(_panel!, "ToAdvanced", new float2(1f, 0f), new float2(1f, 0f),
            new float2(-(Pad + 260f), LinkBottom), new float2(-Pad, LinkBottom + LinkHeight));
        advanced.AttachComponent<DashModeLink>().Setup(dash, EngineSettings.InterfaceMode.Advanced, QuickLocale.ToAdvanced, TextHorizontalAlignment.Right);
        var exit = SettingsUI.Child(_panel!, "Exit", float2.Zero, float2.Zero,
            new float2(Pad, LinkBottom), new float2(Pad + 200f, LinkBottom + LinkHeight));
        exit.AttachComponent<DrawBatchRoot>();
        var word = SettingsUI.FillLabel(exit, "Text", semibold, DashTheme.FontSmall, DashTheme.Negative.WithAlpha(0.8f), TextHorizontalAlignment.Left);
        word.RichText.Value = true;
        word.HitTarget.Value = false;
        ListingStyle.SetText(word, "<u>" + QuickLocale.Exit.Resolve() + "</u>");
        var button = exit.AttachComponent<Button>();
        button.Clicked += (_, _) => QuickActions.Exit(_dash);
        button.HoverEntered += _ => ListingStyle.SetTextColor(word, DashTheme.Negative);
        button.HoverExited += _ => ListingStyle.SetTextColor(word, DashTheme.Negative.WithAlpha(0.8f));
        _exitWord = word;
        LocaleManager.Changed += OnLocaleChanged;
    }

    private Text? _exitWord;

    private void OnLocaleChanged()
    {
        if (IsDestroyed || _exitWord == null || _exitWord.IsDestroyed)
            return;
        ListingStyle.SetText(_exitWord, "<u>" + QuickLocale.Exit.Resolve() + "</u>");
        _statusShown = null;
        Refresh();
    }

    private Slot BuildStatusPopover(Dashboard dash, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font)
    {
        const float pad = 8f;
        var popover = SettingsUI.Child(_panel!, "StatusPopover", new float2(0f, 1f), new float2(0f, 1f),
            new float2(Pad + 66f, -(HeaderHeight + pad * 2f + StatusModesOffered.Length * StatusRow) + 6f),
            new float2(Pad + 66f + StatusMenuWidth, -HeaderHeight + 6f));
        popover.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        SettingsUI.Panel(popover, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        popover.AttachComponent<PointerElement>();
        for (int i = 0; i < StatusModesOffered.Length; i++)
        {
            string mode = StatusModesOffered[i];
            var row = SettingsUI.Child(popover, mode, new float2(0f, 1f), new float2(1f, 1f),
                new float2(pad, -(pad + (i + 1) * StatusRow)), new float2(-pad, -(pad + i * StatusRow)));
            row.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
            var plate = SettingsUI.Panel(row, color.Transparent, color.Transparent, DashTheme.RadiusControl);
            var dot = SettingsUI.Child(row, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(10f, -5f), new float2(20f, 5f));
            SettingsUI.Panel(dot, PeopleFormat.StatusColor(mode), color.Transparent, 5f);
            var name = SettingsUI.Label(row, "Name", font, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(30f, 0f), new float2(-30f, 0f), shrinkToFit: true);
            name.HitTarget.Value = false;
            var check = SettingsUI.Child(row, "Check", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-24f, -7f), new float2(-10f, 7f));
            var image = check.AttachComponent<Image>();
            image.Texture.Target = dash.IconProvider("check");
            image.PreserveAspect.Value = true;
            image.HitTarget.Value = false;
            image.Tint.Value = DashTheme.Accent;
            check.ActiveSelf.Value = false;
            var button = row.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusControl;
            button.Clicked += (_, _) => PickStatus(mode);
            button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.GlassCardHover);
            button.HoverExited += _ => SettingsUI.SetFill(plate, color.Transparent);
            _statusRows.Add((mode, plate, name, check));
        }
        popover.ActiveSelf.Value = false;
        return popover;
    }

    public void SetStatusOpen(bool open)
    {
        if (_statusPopover == null || _statusPopover.IsDestroyed)
            return;
        if (open && Engine.Current?.Social?.SelfId == null)
            open = false;
        ListingStyle.SetActive(_statusPopover, open);
        PaintProfile();
    }

    private void PressProfile()
    {
        var account = _dash?.TopBar?.Account;
        if (account == null || !account.IsSignedIn)
        {
            if (_dash?.DeskScreen is HomeScreen home)
                home.OpenSignIn();
            else
                account?.OpenSignInDialog();
            return;
        }
        SetStatusOpen(!StatusOpen);
    }

    private async void PickStatus(string mode)
    {
        SetStatusOpen(false);
        var social = Engine.Current?.Social;
        if (social == null)
            return;
        var answer = social.SetOwnStatusModeAsync(mode);
        _statusShown = null;
        RefreshStatus();
        await answer;
        World?.RunInUpdates(0, () =>
        {
            if (IsDestroyed)
                return;
            _statusShown = null;
            RefreshStatus();
        });
    }

    private void PaintProfile()
    {
        if (_profilePlate == null || _profilePlate.IsDestroyed)
            return;
        SettingsUI.SetFill(_profilePlate, StatusOpen ? DashTheme.AccentSoft : _profileHovered ? DashTheme.GlassCardHover : color.Transparent);
    }

    private void Layout()
    {
        if (_dash == null || _panelRect == null)
            return;
        var canvas = _dash.Size.Value;
        _laidCanvas = canvas;
        float width = MathF.Min(DesignWidth, MathF.Max(320f, canvas.x - Dashboard.Outer * 2f));
        float height = MathF.Min(DesignHeight, MathF.Max(320f, canvas.y - Dashboard.Outer * 2f));
        SettingsUI.SetOffsets(_panelRect, new float2(-width * 0.5f, -height * 0.5f), new float2(width * 0.5f, height * 0.5f));
        if (_pageHostRect != null)
            SettingsUI.SetOffsets(_pageHostRect, new float2(0f, -MathF.Max(BodyHeight, height - BodyTop - BodyBottom)), float2.Zero);
    }

    public void Refresh()
    {
        if (!_built)
            return;
        RefreshProfile();
        RefreshStatus();
        // a world page's title is the world's name, which can land after the page opened
        if (_page == Page.World && _title != null && _pages[(int)Page.World] is { } worldPage
            && _title.Content.Value != worldPage.Title.Resolve())
            LocaleTextRegistry.Bind(_title, worldPage.Title);
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        bool hasWorld = world != null && !world.IsDestroyed && !world.IsUserspace;
        if (_session != null)
            ListingStyle.SetText(_session, hasWorld ? WorldManager.DisplayName(world) : QuickLocale.NoWorld.Resolve());
        if (_people != null)
            ListingStyle.SetText(_people, hasWorld ? PeopleIn(world!).ToString() : "0");
        if (_clock != null)
            ListingStyle.SetText(_clock, DateTime.Now.ToString("HH:mm"));
        if (_fps != null)
            ListingStyle.SetText(_fps, DashStatusIsland.FpsText());
        SetTabBadge(Tab.Social, SocialBadge());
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
        return count;
    }

    private void RefreshProfile()
    {
        var account = _dash?.TopBar?.Account;
        bool signedIn = account?.IsSignedIn == true;
        _face?.Refresh(account?.ProfileName ?? string.Empty);
        string name = !signedIn ? QuickLocale.SignIn.Resolve()
            : string.IsNullOrEmpty(account!.ProfileName) ? "Dash.Bar.Account".AsLocale("Account").Resolve() : account.ProfileName;
        if (_name != null)
        {
            ListingStyle.SetText(_name, name);
            ListingStyle.SetTextColor(_name, signedIn ? DashTheme.Text : DashTheme.Accent);
        }
    }

    private void RefreshStatus()
    {
        var social = Engine.Current?.Social;
        string? mode = social?.SelfId != null ? social.OwnStatusMode : null;
        string shown = mode ?? string.Empty;
        if (shown == _statusShown)
            return;
        _statusShown = shown;
        var tint = mode == null ? DashTheme.TextMuted : PeopleFormat.StatusColor(mode);
        if (_statusDot != null)
            SettingsUI.SetFill(_statusDot, tint);
        if (_lineDot != null)
            SettingsUI.SetFill(_lineDot, tint);
        if (_statusWord != null)
        {
            ListingStyle.SetText(_statusWord, mode == null ? QuickLocale.SignInHint.Resolve() : PeopleFormat.StatusLabel(mode));
            ListingStyle.SetTextColor(_statusWord, mode == null ? DashTheme.TextDim : DashTheme.Text);
        }
        foreach (var row in _statusRows)
        {
            ListingStyle.SetText(row.Name, PeopleFormat.StatusLabel(row.Mode));
            ListingStyle.SetActive(row.Check, row.Mode == mode);
        }
    }
}
