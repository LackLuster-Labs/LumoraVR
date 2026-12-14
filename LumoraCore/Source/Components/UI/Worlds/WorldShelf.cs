// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// one row of the front page, a heading, as many cards as fit across, arrows to page along and See all for the rest.
// no sideways scroll of its own, a wheel over a shelf has to move the page and not the row -xlinka
internal sealed class WorldShelf
{
    public const float HeaderHeight = 28f;
    public const float Height = HeaderHeight + DashTheme.Gap + WorldCard.DefaultHeight;
    private const float ArrowWidth = 30f;

    private static readonly LocaleText SeeAllLabel = "Worlds.Shelf.SeeAll".AsLocale("See all");

    public readonly Slot Root;
    public readonly string Id;
    public Action<string>? Open;
    public Action? SeeAll;

    private readonly BrowserParts _parts;
    private readonly Text _title;
    private readonly Text _sub;
    private readonly PillButton _prev;
    private readonly PillButton _next;
    private readonly PillButton _all;
    private readonly Slot _row;
    private readonly List<WorldCard> _cards = new();
    private readonly List<string> _keys = new();
    private int _page;
    private int _count;
    private int _columns = 1;

    public WorldShelf(BrowserParts parts, Slot parent, string id)
    {
        _parts = parts;
        Id = id;
        Root = parent.AddSlot("Shelf " + id);
        Root.AttachComponent<RectTransform>();
        BrowserParts.Height(Root, Height);
        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var header = Root.AddSlot("Header");
        header.AttachComponent<RectTransform>();
        header.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(header, HeaderHeight);
        var headerRow = header.AttachComponent<HorizontalLayout>();
        headerRow.Spacing.Value = DashTheme.Gap;
        headerRow.StretchWidth.Value = false;
        headerRow.StretchHeight.Value = true;

        var titleSlot = header.AddSlot("Title");
        titleSlot.AttachComponent<RectTransform>();
        var titleSize = BrowserParts.Flex(titleSlot, 0f, 1f);
        titleSize.MinWidth.Value = titleSize.PreferredWidth.Value = 220f;
        _title = parts.Label(titleSlot, string.Empty, DashTheme.FontHeading, DashTheme.Text, BrowserParts.Weight.Bold);

        var subSlot = header.AddSlot("Sub");
        subSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(subSlot, 1f, 1f);
        _sub = parts.Label(subSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        _prev = parts.AddButton(header, "‹", ArrowWidth, HeaderHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Bold, () => Page(-1));
        _prev.Text.Size.Value = DashTheme.FontHeading;
        _next = parts.AddButton(header, "›", ArrowWidth, HeaderHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Bold, () => Page(1));
        _next.Text.Size.Value = DashTheme.FontHeading;
        _all = parts.AddButton(header, SeeAllLabel.Resolve(), 84f, HeaderHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => SeeAll?.Invoke());
        LocaleTextRegistry.Bind(_all.Text, SeeAllLabel);

        _row = Root.AddSlot("Cards");
        _row.AttachComponent<RectTransform>();
        BrowserParts.Height(_row, WorldCard.DefaultHeight);
        var rowLayout = _row.AttachComponent<HorizontalLayout>();
        rowLayout.Spacing.Value = DashTheme.GapLarge;
        rowLayout.StretchWidth.Value = false;
        rowLayout.StretchHeight.Value = false;
    }

    public int Count => _count;

    public IReadOnlyList<string> ShownKeys => _keys;

    public void SetActive(bool active) => BrowserParts.SetActive(Root, active);

    public bool IsActive => Root.ActiveSelf.Value;

    // returns true when cards were added or removed, the caller then re-lays the page
    public bool Apply(string title, string sub, IReadOnlyList<WorldCardData> items, int columns, PeoplePictureCache faces, int landed,
        bool canSeeAll)
    {
        bool structural = false;
        BrowserParts.SetText(_title, title);
        BrowserParts.SetText(_sub, sub);
        _count = items.Count;
        _columns = System.Math.Max(1, columns);
        int pages = System.Math.Max(1, (_count + _columns - 1) / _columns);
        if (_page > pages - 1)
            _page = pages - 1;
        int start = _page * _columns;
        int shown = System.Math.Clamp(_count - start, 0, _columns);

        while (_cards.Count < shown)
        {
            var card = new WorldCard(_parts, _row, "Card");
            int index = _cards.Count;
            card.Activate = () =>
            {
                if (index < _keys.Count)
                    Open?.Invoke(_keys[index]);
            };
            _cards.Add(card);
            structural = true;
        }
        _keys.Clear();
        for (int i = 0; i < _cards.Count; i++)
        {
            bool on = i < shown;
            if (_cards[i].Root.ActiveSelf.Value != on)
            {
                _cards[i].Root.ActiveSelf.Value = on;
                structural = true;
            }
            if (!on)
                continue;
            var data = items[start + i];
            _keys.Add(data.Key);
            _cards[i].Apply(data, _parts, faces, landed);
        }

        bool paged = pages > 1;
        _prev.SetActive(paged);
        _next.SetActive(paged);
        _prev.SetEnabled(_page > 0);
        _next.SetEnabled(_page < pages - 1);
        _all.SetActive(canSeeAll);
        return structural;
    }

    private void Page(int step)
    {
        int pages = System.Math.Max(1, (_count + _columns - 1) / _columns);
        int page = System.Math.Clamp(_page + step, 0, pages - 1);
        if (page == _page)
            return;
        _page = page;
        Paged?.Invoke();
    }

    // the screen redraws the shelf from its data on the next pass
    public Action? Paged;

    public int PageIndex => _page;
}
