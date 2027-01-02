// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a window and the big menu have the pages in a column on the left, a narrow one has them behind one button on
// top, the small menu only has the folded list - xlinka
public sealed partial class SettingsScreen
{
    private const float NarrowUnder = 800f;
    private const float RailSide = 10f;
    private const float RailTop = 14f;
    private const float HeadTop = 16f;
    private const float ListGap = 14f;
    private const float FoldedGap = 10f;
    // the list runs down to the window's edge and stops this far short of it once it is scrolled to its end
    private const float EndPad = 18f;
    // room for the windows round corner, BarEnd for its resize grip
    private const float RailEnd = 8f;
    private const float BarEnd = 30f;
    private const float PlaceShare = 0.46f;
    private const float FoldedBar = 0.6f;
    private const float RailBar = 0.35f;

    private Slot? _frame;
    private Slot? _rail;
    private Slot? _railRule;
    private Slot? _entryHost;
    private Slot? _entryBar;
    private DashScrollbar? _railScrollbar;
    private SettingsHead? _head;
    private SettingsFinder? _finder;
    private SettingsDropButton? _place;
    private bool _narrow;
    private float _framed = -1f;
    private float _headHeight = -1f;
    // title for a page outside the tree, like a single variable
    private string _otherTitle = string.Empty;

    protected internal override bool ToEdges => true;

    private float RailWidth => InMenu ? BigSideList.Width : SettingsMetrics.SidebarWidth;

    private void BuildFrame(Slot root)
    {
        _frame = root;
        var corner = new float2(0f, 1f);
        if (!Folded)
            BuildRail(root);

        _entryHost = SettingsUI.Fill(root, "Entries");
        _head = new SettingsHead(SettingsUI.Child(root, "Head", corner, corner, float2.Zero, float2.Zero), _fonts, _rowFit, Icon, LeavePage);
        _finder = new SettingsFinder(SettingsUI.Child(root, "Find", corner, corner, float2.Zero, float2.Zero), _fonts, Icon, Find, GoToFirst);

        var viewport = SettingsUI.Fill(_entryHost, "Viewport");
        _entryViewport = SettingsUI.Rect(viewport);
        var mapper = BuildEntryTemplates();
        IListingSource source = Folded ? BuildFold(mapper) : _pageSource!;
        _entryView = ListingView.Attach(viewport, _style, mapper, source);
        viewport.GetComponent<Mask>()!.ShowShape.Value = false;
        // without this a drag-scroll starting on a toggle flips the bloody thing, on release it only flips when the scroll
        // didnt take the drag - xlinka
        if (_entryView.Scroll != null)
            _entryView.Scroll.RowsActOnRelease.Value = true;
        _entryScrollbar = DashScrollbar.OnRightEdge(_entryHost, 0f, 0f, 0f, Folded ? FoldedBar : 1f);
        _entryBar = _entryHost.FindChild("Scrollbar", recursive: false);
        _entryScrollbar.Bind(_entryView.Scroll, _entryViewport,
            _entryView.ContentSlot == null ? null : SettingsUI.Rect(_entryView.ContentSlot), MarkDirty);
        _entryView.EndPadding = Folded ? FoldedGap : EndPad;
        if (Folded)
            _entryView.SetPath(SettingsFoldSource.Path);
        ShowHead();
        FitFrame();
    }

    private void BuildRail(Slot root)
    {
        _rail = SettingsUI.Child(root, "Sidebar", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _railRule = SettingsUI.Child(root, "SidebarRule", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _railRule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        var view = SettingsUI.Fill(_rail, "Viewport", RailSide, RailEnd, RailSide, RailTop + SettingsFinder.Height + DashTheme.Gap);
        var templates = new ListingTemplateMapper { DefaultHeight = 36f };
        templates.MapKind(KindNavCategory, new SettingsNavTemplate(_fonts, PickCategory, PageIcon, IsWithin, () => InMenu));
        templates.MapKind(KindNavPage, new SettingsNavTemplate(_fonts, PickCategory, null, IsWithin, () => InMenu));
        var style = new ListingStyle { Font = _fonts.Medium, RowHeight = 36f, RowSpacing = 3f };
        _sidebarView = ListingView.Attach(view, style, templates, _categories);
        view.GetComponent<Mask>()!.ShowShape.Value = false;
        if (_sidebarView.Scroll != null)
            _sidebarView.Scroll.RowsActOnRelease.Value = false;
        _railScrollbar = DashScrollbar.OnRightEdge(_rail, 2f, RailTop + SettingsFinder.Height + DashTheme.Gap, RailTop, RailBar);
        _railScrollbar.Bind(_sidebarView.Scroll, SettingsUI.Rect(view), _sidebarView.ContentSlot == null ? null : SettingsUI.Rect(_sidebarView.ContentSlot), MarkDirty);
        var corner = new float2(0f, 1f);
        _place = SettingsDropButton.Build(SettingsUI.Child(root, "Place", corner, corner, float2.Zero, float2.Zero), _fonts.Medium, PickPlace);
    }

    protected override void OnFrame(bool inMenu)
    {
        base.OnFrame(inMenu);
        _framed = -1f;
        _sidebarView?.Refresh();
        FitFrame();
    }

    // not laid out yet means a junk width, so take the first parent that was
    private float FrameWidth()
    {
        const float neverLaid = 100f;
        for (var rect = _frame == null ? null : SettingsUI.Rect(_frame); rect != null; rect = rect.RectParent)
        {
            if (rect.ArrangedRect.width > neverLaid)
                return rect.ArrangedRect.width;
        }
        return 0f;
    }

    private float ContentLeft => Folded ? 0f : (_narrow ? 0f : RailWidth + 1f) + (InMenu ? 20f : 22f);

    private float ContentRight => Folded ? DashScrollbar.Width * FoldedBar + 6f : InMenu ? 20f : 26f;

    // a page opened from the folded list hides the search
    private bool FinderShown => !Folded || OnFolds || _find.Length > 0;

    private float ContentTop => Folded ? FinderShown ? SettingsFinder.Height + 12f : 0f : _narrow ? RailTop * 2f + SettingsFinder.Height : HeadTop;

    // runs every frame and nearly always returns early
    private void FitFrame()
    {
        if (_frame == null || _head == null || _finder == null || _entryViewport == null || _entryView == null)
            return;
        float width = MathF.Floor(FrameWidth());
        if (width <= 0f)
            return;
        if (_rowFit.UpdateTextScale())
            _sidebarView?.Refresh();
        if (width != _framed)
        {
            _framed = width;
            LayFrame(width);
        }
        float left = ContentLeft, right = ContentRight, top = ContentTop, room = width - left - right;
        float head = _head.Slot.ActiveSelf.Value ? _head.Layout(room) : 0f;
        if (head != _headHeight)
        {
            _headHeight = head;
            SettingsUI.Place(_head.Slot, left, top, room, head);
            float list = head > 0f ? top + head + ListGap : SettingsFinder.Height + FoldedGap;
            float end = Folded ? 0f : InMenu ? RailEnd : BarEnd, bar = Folded ? FoldedBar : 1f, edge = Folded ? 0f : InMenu ? 1f : 2f;
            SettingsUI.SetOffsets(_entryViewport, new float2(left, Folded ? 0f : 1f), new float2(-right, -list));
            if (_entryBar != null)
                SettingsUI.SetOffsets(SettingsUI.Rect(_entryBar), new float2(-(edge + DashScrollbar.Width * bar), end), new float2(-edge, -list));
        }
        if (_rowFit.Update(room))
        {
            _pageSource!.Width = _rowFit.Width;
            _entryView.Refresh();
        }
    }

    private void LayFrame(float width)
    {
        _headHeight = -1f;
        if (Folded)
        {
            SettingsUI.Place(_finder!.Slot, 0f, 0f, width - ContentRight, SettingsFinder.Height);
            return;
        }
        _narrow = width < NarrowUnder;
        float rail = RailWidth;
        ListingStyle.SetActive(_rail!, !_narrow);
        ListingStyle.SetActive(_railRule!, !_narrow);
        ListingStyle.SetActive(_place!.Slot, _narrow);
        SettingsUI.SetOffsets(SettingsUI.Rect(_rail!), float2.Zero, new float2(rail, 0f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_railRule!), new float2(rail, 0f), new float2(rail + 1f, 0f));
        if (_narrow)
        {
            float left = ContentLeft, room = width - left - ContentRight, place = MathF.Floor(room * PlaceShare);
            SettingsUI.Place(_place.Slot, left, RailTop, place, SettingsFinder.Height);
            SettingsUI.Place(_finder!.Slot, left + place + DashTheme.Gap, RailTop, room - place - DashTheme.Gap, SettingsFinder.Height);
        }
        else
        {
            SettingsUI.Place(_finder!.Slot, RailSide, RailTop, rail - RailSide * 2f, SettingsFinder.Height);
        }
        ShowRail();
        ShowHead();
    }

    private void ShowHead()
    {
        if (_head == null)
            return;
        var page = PageAt(_activeCategory);
        bool under = page is { Parent.Length: > 0 };
        bool shown = !OnFolds;
        string title = page?.Title.Resolve() ?? _otherTitle, line = page?.Blurb.Resolve() ?? string.Empty;
        if (_find.Length > 0)
        {
            shown = true;
            under = false;
            title = FindTitle.Resolve();
            line = DescribeFound();
        }
        ListingStyle.SetActive(_head.Slot, shown);
        if (_finder != null)
            ListingStyle.SetActive(_finder.Slot, FinderShown);
        // with a left column that already is the way back
        _head.Show(title, line, under && (Folded || _narrow));
        _headHeight = -1f;
    }

    private void TitlePage(string title)
    {
        _otherTitle = title;
        ShowHead();
    }

    // narrow layout only, every page in one list
    private void PickPlace()
    {
        var places = new List<SettingsPage>();
        var request = new ModalRequest
        {
            Title = "Settings.Pages.Pick".AsLocale("Where to"),
            SearchChoices = true,
            CloseOnChoice = true,
            Invoker = _place!.Slot,
            ChoiceChanged = index =>
            {
                if (index >= 0 && index < places.Count)
                    OpenPage(places[index].Path);
            },
        };
        foreach (var page in PagesUnder(string.Empty))
        {
            Offer(page);
            foreach (var under in PagesUnder(page.Path))
                Offer(under);
        }
        request.AddOption("Modal.Cancel".AsLocale("Cancel"));
        ModalHost.For(_place.Slot)?.Open(request);

        void Offer(SettingsPage page)
        {
            if (page.Path == _activeCategory)
                request.SelectedChoice = places.Count;
            places.Add(page);
            request.AddChoice(NameOf(page), page.CardLine);
        }
    }

    private LocaleText NameOf(SettingsPage page)
        => PageAt(page.Parent) is { } parent ? "Settings.Pages.Under".AsLocale("{0}, {1}", parent.Title.Resolve(), page.Title.Resolve()) : page.Title;
}
