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
    private const float RootHeight = 38f;
    private const float RowHeight = 34f;
    private const float RowSpacing = 3f;
    private const float Side = 10f;
    private const float Top = 14f;
    private const float Icon = 17f;
    private const float Radius = 9f;
    private const float FootHeight = 32f;
    private const float SyncLine = 15f;
    private static readonly color Hue = ActionColour.Of(ActionColour.Inventory);
    private const float RowInset = 12f;
    private const float Indent = 13f;
    private const float StepInset = 22f;
    private const float CountGutter = 40f;
    private const float MarkSize = 22f;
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
    private readonly Slot _foot;
    private readonly Text _sync;
    private readonly PillButton _newFolder;
    private readonly PillButton _addLink;
    private int _syncLines = -1;
    private readonly RoundedPanel _incomingPanel;
    private readonly Text _incomingName;
    private readonly Chip _incomingCount;
    private readonly Image _incomingGlyph;
    private bool _incomingHovered;
    private static color IncomingInk => InventoryCard.IncomingInk;
    private int _incoming = -1;
    private int _selectedFilter = -1;

    public InventorySidebar(BrowserParts parts, Slot parent, Action newFolder, Action addLink)
    {
        _parts = parts;
        Root = SettingsUI.Child(parent, "Sidebar", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(BigSideList.Width + 1f, 0f));
        var rule = SettingsUI.Child(Root, "Rule", new float2(1f, 0f), float2.One, new float2(-1f, 0f), float2.Zero);
        rule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        _pictures = new PeoplePictureCache(Root.AddSlot("Pictures"));

        var viewport = Root.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        BrowserParts.Fill(_viewportRect);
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
        _scrollbar = DashScrollbar.OnRightEdge(Root, 2f, Top, Top, 0.35f);
        _scrollbar.Bind(scroll, _viewportRect, _contentRect);

        var column = content.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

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
        _incomingPanel = BrowserParts.Panel(incoming, color.Transparent, Radius);
        _incomingGlyph = GlyphOf(incoming, "save", IncomingInk);
        _incomingName = LocaleTextRegistry.Bind(_parts.Label(incoming, string.Empty, 14f, IncomingInk, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, RowInset + Icon + 10f, CountGutter), InventoryScreenLocale.Incoming);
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

        var line = content.AddSlot("Line");
        line.AttachComponent<RectTransform>();
        BrowserParts.Height(line, 1f).Margin.Value = new float4(2f, 8f, 2f, 8f);
        line.AttachComponent<Image>().Tint.Value = BigPaint.Rule;

        _filters = content.AddSlot("Filters");
        _filters.AttachComponent<RectTransform>();
        var filterColumn = _filters.AttachComponent<VerticalLayout>();
        filterColumn.Spacing.Value = RowSpacing;
        filterColumn.StretchWidth.Value = true;
        filterColumn.StretchHeight.Value = false;

        _foot = SettingsUI.Child(Root, "Foot", float2.Zero, new float2(1f, 0f), new float2(Side, Top), new float2(-(Side + 1f), Top + FootHeight));
        var actions = SettingsUI.Child(_foot, "Actions", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FootHeight));
        var actionRow = actions.AttachComponent<HorizontalLayout>();
        actionRow.Spacing.Value = 6f;
        actionRow.StretchWidth.Value = true;
        actionRow.StretchHeight.Value = true;
        _newFolder = FootButton(actions, InventoryScreenLocale.NewFolder, newFolder);
        _addLink = FootButton(actions, InventoryScreenLocale.AddLink, addLink);
        _sync = SettingsUI.Label(_foot, "Sync", _parts.FontFor(BrowserParts.Weight.Regular), 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(2f, FootHeight + 6f), float2.Zero);
        _sync.WordWrap.Value = true;
        _sync.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _sync.HitTarget.Value = false;
        SetSync(string.Empty, warns: false);
    }

    private PillButton FootButton(Slot row, in LocaleText word, Action press)
    {
        var button = _parts.AddButton(row, word.Resolve(), 0f, FootHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Semibold, press);
        LocaleTextRegistry.Bind(button.Text, word);
        button.Text.Size.Value = DashTheme.FontSmall;
        BrowserParts.SetOutline(button.Panel, BigPaint.CardRim, 1f);
        return button;
    }

    // empty = no line and its room goes to the rows
    public void SetSync(string words, bool warns)
    {
        BrowserParts.SetText(_sync, words);
        BrowserParts.SetColor(_sync.Color, warns ? DashTheme.Warning : DashTheme.TextMuted);
        int lines = words.Length == 0 ? 0 : System.Math.Min(3, BigAction.LinesFor(words, 12f, BigSideList.Width - Side * 2f - 4f));
        if (lines == _syncLines)
            return;
        _syncLines = lines;
        float foot = FootHeight + (lines > 0 ? 6f + lines * SyncLine : 0f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_foot), new float2(Side, Top), new float2(-(Side + 1f), Top + foot));
        SettingsUI.SetOffsets(_viewportRect, new float2(Side, Top + foot + 8f), new float2(-(Side + 1f), -Top));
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

    private static Image GlyphOf(Slot row, string icon, in color tint)
    {
        var glyph = SettingsUI.Child(row, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(RowInset, -Icon * 0.5f), new float2(RowInset + Icon, Icon * 0.5f)).AttachComponent<Image>();
        glyph.Texture.Target = Dashboard.Of(row)?.IconProvider(icon)!;
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = tint;
        return glyph;
    }

    private void PaintIncoming()
    {
        var fill = _incomingHovered ? IncomingInk.WithAlpha(0.22f) : _incoming > 0 ? IncomingInk.WithAlpha(0.12f) : color.Transparent;
        BrowserParts.SetColor(_incomingPanel.Color, fill);
        BrowserParts.SetColor(_incomingName.Color, _incoming > 0 || _incomingHovered ? IncomingInk : IncomingInk.WithAlpha(0.7f));
        SettingsUI.SetTint(_incomingGlyph, _incomingName.Color.Value);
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
        var hue = root.IsGroup ? root.Tint : Hue;
        var fill = lit ? BigPaint.On(hue) : color.Transparent;
        var panel = BrowserParts.Panel(slot, fill, Radius, lit ? BigPaint.OnRim(hue) : null, 1f);

        var markHost = slot.AddSlot("Mark");
        var markRect = markHost.AttachComponent<RectTransform>();
        markRect.AnchorMin.Value = new float2(0f, 0.5f);
        markRect.AnchorMax.Value = new float2(0f, 0.5f);
        float mark = root.IsGroup ? MarkSize : Icon;
        markRect.OffsetMin.Value = new float2(RowInset, -mark * 0.5f);
        markRect.OffsetMax.Value = new float2(RowInset + mark, mark * 0.5f);
        if (root.IsGroup)
        {
            var picture = GroupMark.Build(markHost, _parts.FontFor(BrowserParts.Weight.Bold), 6f, 10f);
            picture.Bind(_pictures, root.IconHash, MarkLetters(root), root.Place.Name, root.Tint);
            _marks.Add((picture, root));
        }
        else
        {
            var picture = markHost.AttachComponent<ImageProvider>();
            picture.GenerateMipmaps.Value = false;
            picture.URL.Value = OwnIcon;
            var image = markHost.AttachComponent<Image>();
            image.Texture.Target = picture;
            image.Tint.Value = lit ? Hue : DashTheme.TextDim;
        }

        // note keeps its width on the right, a long group name truncates with an ellipsis instead of running under it
        float textLeft = RowInset + mark + (root.IsGroup ? 5f : 10f);
        float noteRoom = root.Note.Length > 0 ? 12f + BigAction.Letters(root.Note) * 0.9f : 8f;
        var name = _parts.Label(slot, root.Place.Name, 14f, open ? DashTheme.Text : DashTheme.TextDim, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, textLeft, noteRoom).Shrinks();
        name.Ellipsis.Value = true;
        if (root.Note.Length > 0)
        {
            _parts.Label(slot, root.Note, DashTheme.FontLabel, root.Warns ? DashTheme.Warning : DashTheme.TextMuted,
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
        var panel = BrowserParts.Panel(slot, fill, Radius, DashTheme.Warning.WithAlpha(0.45f), 1f);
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
        if (!library && !shared && !root.IsGroup)
            tint = Hue;
        var fill = last ? BigPaint.On(tint) : color.Transparent;
        var panel = BrowserParts.Panel(slot, fill, Radius, last ? BigPaint.OnRim(tint) : null, 1f);
        float inset = StepInset + (depth - 1) * Indent;
        string label = "› " + BrowserParts.Truncate(step.Name, System.Math.Max(8, 19 - depth));
        if (shared && !library && step.OwnerName.Length > 0)
            label += " · " + BrowserParts.Truncate(step.OwnerName, 8);
        var ink = last ? DashTheme.Text : library ? InventoryCard.LibraryInk : shared ? InventoryCard.ShareInk : DashTheme.TextDim;
        _parts.Label(slot, label, DashTheme.FontSmall, ink, last ? BrowserParts.Weight.Semibold : BrowserParts.Weight.Regular,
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

    public void AddFilter(int id, in LocaleText label, string icon)
    {
        var slot = _filters.AddSlot(LocaleManager.ResolveEnglish(in label));
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, RowHeight);
        var panel = BrowserParts.Panel(slot, color.Transparent, Radius);
        var name = LocaleTextRegistry.Bind(_parts.Label(slot, string.Empty, 14f, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, RowInset + Icon + 10f, CountGutter), in label);
        var count = _parts.Label(slot, string.Empty, DashTheme.FontLabel, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Right, 0f, RowInset);
        var row = new Row(id, panel, name, count, color.Transparent, false) { Glyph = GlyphOf(slot, icon, DashTheme.TextDim) };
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
        public Image? Glyph;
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
            // a lit filter is a step dimmer than the open place, two equally bright rows would read as two open places
            BrowserParts.SetColor(_panel.Color, _selected ? _hovered ? DashTheme.SurfaceHover : DashTheme.Surface : _hovered ? DashTheme.Surface : _rest);
            if (_name == null)
                return;
            BrowserParts.SetOutline(_panel, _selected ? BigPaint.CardRim : color.Transparent, _selected ? 1f : 0f);
            BrowserParts.SetColor(_name.Color, _selected ? DashTheme.Text : DashTheme.TextDim);
            if (Glyph != null)
                SettingsUI.SetTint(Glyph, _selected ? Hue : DashTheme.TextDim);
        }
    }
}
