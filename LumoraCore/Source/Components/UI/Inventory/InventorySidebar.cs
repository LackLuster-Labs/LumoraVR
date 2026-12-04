// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class InventorySidebar
{
    public const float Width = 200f;
    private const float RootHeight = 34f;
    private const float RowHeight = 27f;
    private const float RowSpacing = 3f;
    private const float RowInset = 12f;
    private const float Indent = 13f;
    private const float StepInset = 22f;
    private const float CountGutter = 40f;
    private const float MarkSize = 22f;
    private const float Stripe = 3f;
    private static readonly Uri OwnIcon = new("res://Assets/Textures/Icons/inventory.svg");

    public readonly Slot Root;
    // root index, pressed while another root is open
    public Action<int>? RootPicked;
    // chain step index, 0 = the root itself
    public Action<int>? StepPicked;
    // root index whose pending delete requests were picked
    public Action<int>? RequestsPicked;
    public Action<int>? FilterPicked;
    public Action? IncomingPicked;

    private readonly BrowserParts _parts;
    private readonly PeoplePictureCache _pictures;
    private readonly RectTransform _viewportRect;
    private readonly RectTransform _contentRect;
    private readonly DashScrollbar _scrollbar;
    private readonly Slot _tree;
    private readonly LayoutElement _treeElement;
    private readonly List<(GroupMark mark, InventoryRoot root)> _marks = new();
    private readonly Slot _filters;
    private readonly List<Row> _filterRows = new();
    private readonly List<(RectTransform rect, InventoryPlace place)> _treeRects = new();
    private readonly PillButton _newFolder;
    private readonly PillButton _addLink;
    private readonly RoundedPanel _incomingPanel;
    private readonly Text _incomingName;
    private readonly Chip _incomingCount;
    private bool _incomingHovered;
    private static color IncomingInk => InventoryCard.IncomingInk;
    private int _incoming = -1;
    private int _selectedFilter = -1;

    public InventorySidebar(BrowserParts parts, Slot parent, Action newFolder, Action addLink)
    {
        _parts = parts;
        Root = parent.AddSlot("Sidebar");
        Root.AttachComponent<RectTransform>();
        var element = Root.AttachComponent<LayoutElement>();
        element.MinWidth.Value = Width;
        element.PreferredWidth.Value = Width;
        element.FlexibleWidth.Value = 0f;
        element.FlexibleHeight.Value = 1f;
        _pictures = new PeoplePictureCache(Root.AddSlot("Pictures"));

        var viewport = Root.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        BrowserParts.Fill(_viewportRect);
        _viewportRect.OffsetMax.Value = new float2(-(DashScrollbar.Width + RowSpacing), 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.RowsActOnRelease.Value = true;

        var content = viewport.AddSlot("Content");
        _contentRect = content.AttachComponent<RectTransform>();
        _contentRect.AnchorMin.Value = new float2(0f, 1f);
        _contentRect.AnchorMax.Value = float2.One;
        _contentRect.OffsetMin.Value = new float2(0f, -RootHeight);
        _contentRect.OffsetMax.Value = float2.Zero;
        scroll.Content.Target = _contentRect;
        _scrollbar = DashScrollbar.OnRightEdge(Root, 0f, 0f, 0f);
        _scrollbar.Bind(scroll, _viewportRect, _contentRect);

        var column = content.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var heading = content.AddSlot("Heading");
        heading.AttachComponent<RectTransform>();
        BrowserParts.Height(heading, 22f);
        LocaleTextRegistry.Bind(_parts.Label(heading, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, RowInset, 0f), InventoryScreenLocale.Inventories);

        _tree = content.AddSlot("Tree");
        _tree.AttachComponent<RectTransform>();
        var treeColumn = _tree.AttachComponent<VerticalLayout>();
        treeColumn.Spacing.Value = RowSpacing;
        treeColumn.StretchWidth.Value = true;
        treeColumn.StretchHeight.Value = false;
        _treeElement = _tree.AttachComponent<LayoutElement>();
        _treeElement.MinHeight.Value = RootHeight;
        _treeElement.PreferredHeight.Value = RootHeight;
        _treeElement.FlexibleHeight.Value = 0f;

        // shares waiting on a yes, in their own colour with a count pill, under the inventories - xlinka
        var incoming = content.AddSlot("Incoming");
        incoming.AttachComponent<RectTransform>();
        BrowserParts.Height(incoming, RowHeight + 2f).Margin.Value = new float4(0f, 4f, 0f, 0f);
        _incomingPanel = BrowserParts.Panel(incoming, color.Transparent, DashTheme.RadiusControl, IncomingInk.WithAlpha(0.4f), 1f);
        var dot = incoming.AddSlot("Dot");
        var dotRect = dot.AttachComponent<RectTransform>();
        dotRect.AnchorMin.Value = new float2(0f, 0.5f);
        dotRect.AnchorMax.Value = new float2(0f, 0.5f);
        dotRect.OffsetMin.Value = new float2(RowInset + 3f, -4f);
        dotRect.OffsetMax.Value = new float2(RowInset + 11f, 4f);
        BrowserParts.Panel(dot, IncomingInk, 4f);
        _incomingName = LocaleTextRegistry.Bind(_parts.Label(incoming, string.Empty, DashTheme.FontBody, IncomingInk, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, RowInset + 20f, CountGutter), InventoryScreenLocale.Incoming);
        _incomingCount = _parts.AddChip(incoming, string.Empty, IncomingInk, DashTheme.TextOnLight, 30f);
        var countRect = _incomingCount.Root.GetComponent<RectTransform>()!;
        countRect.AnchorMin.Value = new float2(1f, 0.5f);
        countRect.AnchorMax.Value = new float2(1f, 0.5f);
        countRect.OffsetMin.Value = new float2(-(RowInset + 30f), -DashTheme.ChipHeight * 0.5f);
        countRect.OffsetMax.Value = new float2(-RowInset, DashTheme.ChipHeight * 0.5f);
        var incomingButton = incoming.AttachComponent<Button>();
        incomingButton.HoverEntered += _ => { _incomingHovered = true; PaintIncoming(); };
        incomingButton.HoverExited += _ => { _incomingHovered = false; PaintIncoming(); };
        incomingButton.Clicked += (_, _) => IncomingPicked?.Invoke();
        SetIncoming(0);

        var spacer = content.AddSlot("Spacer");
        spacer.AttachComponent<RectTransform>();
        var spacerElement = spacer.AttachComponent<LayoutElement>();
        spacerElement.MinHeight.Value = RowSpacing;
        spacerElement.PreferredHeight.Value = RowSpacing;
        spacerElement.FlexibleHeight.Value = 1f;
        spacerElement.FlexibleWidth.Value = 1f;

        var showHeading = content.AddSlot("ShowHeading");
        showHeading.AttachComponent<RectTransform>();
        BrowserParts.Height(showHeading, 22f);
        LocaleTextRegistry.Bind(_parts.Label(showHeading, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, RowInset, 0f), InventoryScreenLocale.ShowHeading);

        _filters = content.AddSlot("Filters");
        _filters.AttachComponent<RectTransform>();
        var filterColumn = _filters.AttachComponent<VerticalLayout>();
        filterColumn.Spacing.Value = RowSpacing;
        filterColumn.StretchWidth.Value = true;
        filterColumn.StretchHeight.Value = false;

        var divider = content.AddSlot("Divider");
        divider.AttachComponent<RectTransform>();
        var dividerElement = BrowserParts.Height(divider, 1f);
        dividerElement.Margin.Value = new float4(0f, 6f, 0f, 6f);
        divider.AttachComponent<Image>().Tint.Value = DashTheme.Divider;

        var actions = content.AddSlot("Actions");
        actions.AttachComponent<RectTransform>();
        BrowserParts.Height(actions, DashTheme.ControlHeight);
        var actionRow = actions.AttachComponent<HorizontalLayout>();
        actionRow.Spacing.Value = 6f;
        actionRow.StretchWidth.Value = true;
        actionRow.StretchHeight.Value = true;
        _newFolder = _parts.AddButton(actions, InventoryScreenLocale.NewFolder.Resolve(), 0f, DashTheme.ControlHeight, DashTheme.Accent,
            DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent, BrowserParts.Weight.Semibold, newFolder);
        _addLink = _parts.AddButton(actions, InventoryScreenLocale.AddLink.Resolve(), 0f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, addLink);
        LocaleTextRegistry.Bind(_newFolder.Text, InventoryScreenLocale.NewFolder);
        LocaleTextRegistry.Bind(_addLink.Text, InventoryScreenLocale.AddLink);
        _newFolder.Text.Size.Value = DashTheme.FontBody;
        _addLink.Text.Size.Value = DashTheme.FontBody;
    }

    // the pill shows while anything waits, the row stays so Blocked from sharing is always reachable
    public void SetIncoming(int count)
    {
        if (_incoming == count)
            return;
        _incoming = count;
        BrowserParts.SetActive(_incomingCount.Root, count > 0);
        _incomingCount.Set(count > 99 ? "99+" : count.ToString(), IncomingInk, DashTheme.TextOnLight);
        PaintIncoming();
    }

    private void PaintIncoming()
    {
        var fill = _incomingHovered ? IncomingInk.WithAlpha(0.22f) : _incoming > 0 ? IncomingInk.WithAlpha(0.12f) : color.Transparent;
        BrowserParts.SetColor(_incomingPanel.Color, fill);
        BrowserParts.SetColor(_incomingName.Color, _incoming > 0 || _incomingHovered ? IncomingInk : IncomingInk.WithAlpha(0.7f));
    }

    // new folder wherever the account can edit, links only land in its own inventory
    public void SetActions(bool canMakeFolder, bool canAddLink)
    {
        _newFolder.SetEnabled(canMakeFolder);
        _addLink.SetEnabled(canAddLink);
    }

    // every root, the open one with its chain under it. the last chain step, the current folder, is lit and at the
    // root the
    // root row is lit
    public void SetTree(IReadOnlyList<InventoryRoot> roots, int active, IReadOnlyList<InventoryPlace> chain)
    {
        _tree.DestroyChildren();
        _treeRects.Clear();
        _marks.Clear();
        int rows = 0;
        float full = 0f;
        for (int r = 0; r < roots.Count; r++)
        {
            var root = roots[r];
            bool open = r == active;
            var rootRect = AddRoot(root, r, open, open && chain.Count <= 1);
            full += RootHeight;
            rows++;
            if (root.Requests > 0)
            {
                AddRequests(root, r);
                full += RowHeight;
                rows++;
            }
            if (!open)
                continue;
            if (chain.Count > 0)
                _treeRects.Add((rootRect, chain[0]));
            for (int i = 1; i < chain.Count; i++)
            {
                AddStep(root, chain[i], i, i == chain.Count - 1);
                full += RowHeight;
                rows++;
            }
        }
        full += System.Math.Max(0, rows - 1) * RowSpacing;
        if (_treeElement.MinHeight.Value != full)
            _treeElement.MinHeight.Value = full;
        if (_treeElement.PreferredHeight.Value != full)
            _treeElement.PreferredHeight.Value = full;
    }

    private RectTransform AddRoot(in InventoryRoot root, int index, bool open, bool lit)
    {
        var slot = _tree.AddSlot(root.Place.Name);
        var rect = slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, RootHeight);
        var fill = lit ? root.Tint.WithAlpha(0.9f) : open ? root.Tint.WithAlpha(0.16f) : color.Transparent;
        var panel = BrowserParts.Panel(slot, fill, DashTheme.RadiusControl, open && !lit ? root.Tint.WithAlpha(0.35f) : null, 1f);

        if (root.IsGroup)
        {
            var stripe = slot.AddSlot("Stripe");
            var stripeRect = stripe.AttachComponent<RectTransform>();
            stripeRect.AnchorMin.Value = new float2(0f, 0f);
            stripeRect.AnchorMax.Value = new float2(0f, 1f);
            stripeRect.OffsetMin.Value = new float2(1f, 6f);
            stripeRect.OffsetMax.Value = new float2(1f + Stripe, -6f);
            BrowserParts.Panel(stripe, lit ? DashTheme.OnAccent : root.Tint, Stripe * 0.5f);
        }

        var markHost = slot.AddSlot("Mark");
        var markRect = markHost.AttachComponent<RectTransform>();
        markRect.AnchorMin.Value = new float2(0f, 0.5f);
        markRect.AnchorMax.Value = new float2(0f, 0.5f);
        markRect.OffsetMin.Value = new float2(RowInset, -MarkSize * 0.5f);
        markRect.OffsetMax.Value = new float2(RowInset + MarkSize, MarkSize * 0.5f);
        if (root.IsGroup)
        {
            var mark = GroupMark.Build(markHost, _parts.FontFor(BrowserParts.Weight.Bold), 6f, 10f);
            mark.Bind(_pictures, root.IconHash, MarkLetters(root), root.Place.Name, root.Tint);
            _marks.Add((mark, root));
        }
        else
        {
            var picture = markHost.AttachComponent<ImageProvider>();
            picture.GenerateMipmaps.Value = false;
            picture.URL.Value = OwnIcon;
            var image = markHost.AttachComponent<Image>();
            image.Texture.Target = picture;
            image.Tint.Value = lit ? DashTheme.OnAccent : DashTheme.TextDim;
        }

        // note keeps its width on the right, a long group name truncates with an ellipsis instead of running under it
        float textLeft = RowInset + MarkSize + 9f;
        float noteRoom = root.Note.Length > 0 ? 12f + root.Note.Length * 5.6f : 8f;
        var name = _parts.Label(slot, BrowserParts.Truncate(root.Place.Name, 18), DashTheme.FontBody,
            lit ? DashTheme.OnAccent : root.IsGroup ? root.Ink : DashTheme.Text, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, textLeft, noteRoom);
        name.Ellipsis.Value = true;
        if (root.Note.Length > 0)
        {
            _parts.Label(slot, root.Note, DashTheme.FontLabel,
                lit ? DashTheme.OnAccent.WithAlpha(0.8f) : root.Warns ? DashTheme.Warning : DashTheme.TextMuted,
                root.Warns ? BrowserParts.Weight.Semibold : BrowserParts.Weight.Regular, TextHorizontalAlignment.Right, 0f, 9f);
        }

        var row = new Row(index, panel, null, null, fill, lit);
        var button = slot.AttachComponent<Button>();
        button.HoverEntered += _ => row.SetHovered(true);
        button.HoverExited += _ => row.SetHovered(false);
        int target = index;
        button.Clicked += (_, _) =>
        {
            if (open)
                StepPicked?.Invoke(0);
            else
                RootPicked?.Invoke(target);
        };
        return rect;
    }

    private void AddRequests(in InventoryRoot root, int index)
    {
        var slot = _tree.AddSlot("Requests");
        BrowserParts.Height(slot, RowHeight);
        var fill = DashTheme.Warning.WithAlpha(0.12f);
        var panel = BrowserParts.Panel(slot, fill, DashTheme.RadiusControl, DashTheme.Warning.WithAlpha(0.45f), 1f);
        _parts.Label(slot, InventoryScreenLocale.SidebarRequests(root.Requests).Resolve(), DashTheme.FontSmall, DashTheme.Warning,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, StepInset, 6f);
        _parts.Label(slot, InventoryScreenLocale.Review.Resolve(), DashTheme.FontLabel, DashTheme.Warning.WithAlpha(0.8f), BrowserParts.Weight.Regular,
            TextHorizontalAlignment.Right, 0f, 10f);
        var row = new Row(index, panel, null, null, fill, false);
        var button = slot.AttachComponent<Button>();
        button.HoverEntered += _ => row.SetHovered(true);
        button.HoverExited += _ => row.SetHovered(false);
        int target = index;
        button.Clicked += (_, _) => RequestsPicked?.Invoke(target);
    }

    private void AddStep(in InventoryRoot root, in InventoryPlace step, int depth, bool last)
    {
        bool shared = !string.Equals(step.OwnerId ?? string.Empty, root.Place.OwnerId ?? string.Empty, StringComparison.Ordinal);
        bool library = step.IsLibrary;
        var tint = library ? InventoryCard.LibraryInk : shared ? InventoryCard.ShareInk : root.Tint;
        var slot = _tree.AddSlot(step.Name);
        var rect = slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, RowHeight);
        var fill = last ? tint.WithAlpha(0.9f) : color.Transparent;
        var panel = BrowserParts.Panel(slot, fill, DashTheme.RadiusControl);
        float inset = StepInset + (depth - 1) * Indent;
        string label = "› " + BrowserParts.Truncate(step.Name, System.Math.Max(8, 19 - depth));
        if (shared && !library && step.OwnerName.Length > 0)
            label += " · " + BrowserParts.Truncate(step.OwnerName, 8);
        var ink = last ? (shared ? DashTheme.TextOnLight : DashTheme.OnAccent) : library ? InventoryCard.LibraryInk : shared ? InventoryCard.ShareInk : DashTheme.TextDim;
        _parts.Label(slot, label, DashTheme.FontBody, ink, last ? BrowserParts.Weight.Semibold : BrowserParts.Weight.Regular,
            TextHorizontalAlignment.Left, inset, 6f);
        _treeRects.Add((rect, step));
        if (last)
            return;
        var row = new Row(depth, panel, null, null, fill, false);
        var button = slot.AttachComponent<Button>();
        button.HoverEntered += _ => row.SetHovered(true);
        button.HoverExited += _ => row.SetHovered(false);
        int target = depth;
        button.Clicked += (_, _) => StepPicked?.Invoke(target);
    }

    public void Tick()
    {
        RefreshLayout();
        if (!_pictures.Settle())
            return;
        foreach (var (mark, root) in _marks)
            mark.Bind(_pictures, root.IconHash, MarkLetters(root), root.Place.Name, root.Tint);
    }

    // a 22 unit mark fits three letters max, longer tags fall back to the name's initials
    private static string MarkLetters(in InventoryRoot root)
        => root.Tag.Length is > 0 and <= 3 ? root.Tag : PeopleFormat.Initials(root.Place.Name);

    private void RefreshLayout()
    {
        float viewportHeight = _viewportRect.ArrangedRect.height;
        if (!float.IsFinite(viewportHeight) || viewportHeight <= 0f)
            return;
        // minimum includes the margins but not yesterday's stretched spacer - xlinka
        float height = MathF.Max(viewportHeight, LayoutSizing.GetMetrics(_contentRect, LayoutDirection.Vertical).Min);
        if (!float.IsFinite(height))
            return;
        var offset = new float2(_contentRect.OffsetMin.Value.x, -height);
        if (_contentRect.OffsetMin.Value != offset)
            _contentRect.OffsetMin.Value = offset;
        _scrollbar.Refresh();
    }

    public InventoryPlace? DropPlaceAt(UIInteractionContext context)
    {
        if (!_viewportRect.ArrangedRect.Contains(context.PointIn(_viewportRect.Slot)))
            return null;
        foreach (var (rect, place) in _treeRects)
        {
            if (!rect.IsDestroyed && rect.Slot.IsActive && rect.ArrangedRect.Contains(context.PointIn(rect.Slot)))
                return place;
        }
        return null;
    }

    public void AddFilter(int id, in LocaleText label)
    {
        var slot = _filters.AddSlot(LocaleManager.ResolveEnglish(in label));
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, RowHeight);
        var panel = BrowserParts.Panel(slot, color.Transparent, DashTheme.RadiusControl);
        var name = LocaleTextRegistry.Bind(_parts.Label(slot, string.Empty, DashTheme.FontBody, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, RowInset, CountGutter), in label);
        var count = _parts.Label(slot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Right, 0f, RowInset);
        var row = new Row(id, panel, name, count, color.Transparent, false);
        _filterRows.Add(row);
        var button = slot.AttachComponent<Button>();
        button.HoverEntered += _ => row.SetHovered(true);
        button.HoverExited += _ => row.SetHovered(false);
        button.Clicked += (_, _) => FilterPicked?.Invoke(id);
        row.Repaint();
    }

    public void SetCount(int id, int count)
    {
        for (int i = 0; i < _filterRows.Count; i++)
        {
            if (_filterRows[i].Id != id)
                continue;
            BrowserParts.SetText(_filterRows[i].Count, count > 0 ? count.ToString() : string.Empty);
            return;
        }
    }

    public void SelectFilter(int id)
    {
        _selectedFilter = id;
        for (int i = 0; i < _filterRows.Count; i++)
            _filterRows[i].SetSelected(_filterRows[i].Id == id);
    }

    public int SelectedFilter => _selectedFilter;

    // painted by hand, a StateTint would own the panel colour and refuse the selection write -xlinka
    private sealed class Row
    {
        public readonly int Id;
        public readonly Text? Count;
        private readonly RoundedPanel _panel;
        private readonly Text? _name;
        private readonly color _rest;
        private readonly bool _lit;
        private bool _hovered;
        private bool _selected;

        public Row(int id, RoundedPanel panel, Text? name, Text? count, in color rest, bool lit)
        {
            Id = id;
            _panel = panel;
            _name = name;
            Count = count;
            _rest = rest;
            _lit = lit;
        }

        public void SetHovered(bool value)
        {
            _hovered = value;
            Repaint();
        }

        public void SetSelected(bool value)
        {
            _selected = value;
            Repaint();
        }

        public void Repaint()
        {
            if (_lit)
                return;
            var fill = _selected ? DashTheme.Accent : _hovered ? DashTheme.SurfaceHover : _rest;
            BrowserParts.SetColor(_panel.Color, fill);
            if (_name != null)
                BrowserParts.SetColor(_name.Color, _selected ? DashTheme.OnAccent : DashTheme.TextDim);
            if (Count != null)
                BrowserParts.SetColor(Count.Color, _selected ? DashTheme.OnAccent.WithAlpha(0.85f) : DashTheme.TextMuted);
        }
    }
}
