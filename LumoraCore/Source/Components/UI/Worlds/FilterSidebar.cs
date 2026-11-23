// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class FilterSidebar
{
    public const float Width = 172f;
    public const float RowHeight = 30f;
    public const float RowSpacing = 3f;
    public const float RowInset = 14f;
    // room for the count on the right so a long filter name stops before it, not over it
    private const float CountGutter = 44f;

    public readonly Slot Root;
    public Action<int>? Picked;

    private readonly BrowserParts _parts;
    private readonly Slot _list;
    private readonly List<Row> _rows = new();
    private int _selected = -1;

    public FilterSidebar(BrowserParts parts, Slot parent, string actionLabel, Action onAction)
    {
        _parts = parts;
        Root = parent.AddSlot("Sidebar");
        Root.AttachComponent<RectTransform>();
        var element = Root.AttachComponent<LayoutElement>();
        element.MinWidth.Value = Width;
        element.PreferredWidth.Value = Width;
        element.FlexibleWidth.Value = 0f;
        element.FlexibleHeight.Value = 1f;

        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;

        _list = Root.AddSlot("Filters");
        _list.AttachComponent<RectTransform>();
        var listColumn = _list.AttachComponent<VerticalLayout>();
        listColumn.Spacing.Value = RowSpacing;
        listColumn.ForceExpandWidth.Value = true;
        listColumn.ForceExpandHeight.Value = false;

        var spacer = Root.AddSlot("Spacer");
        spacer.AttachComponent<RectTransform>();
        var spacerElement = spacer.AttachComponent<LayoutElement>();
        spacerElement.MinHeight.Value = RowSpacing;
        spacerElement.PreferredHeight.Value = RowSpacing;
        spacerElement.FlexibleHeight.Value = 1f;
        spacerElement.FlexibleWidth.Value = 1f;

        var divider = Root.AddSlot("Divider");
        divider.AttachComponent<RectTransform>();
        var dividerElement = BrowserParts.Height(divider, 1f);
        dividerElement.Margin.Value = new float4(0f, 6f, 0f, 6f);
        divider.AttachComponent<Image>().Tint.Value = DashTheme.Divider;

        var action = _parts.AddButton(Root, actionLabel, 0f, DashTheme.ControlHeight, DashTheme.Accent,
            DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent,
            BrowserParts.Weight.Semibold, onAction);
        action.Text.Size.Value = DashTheme.FontBody;
    }

    public void AddFilter(int id, string label)
    {
        var slot = _list.AddSlot(label);
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, RowHeight);
        var panel = BrowserParts.Panel(slot, color.Transparent, DashTheme.RadiusControl);

        var name = _parts.Label(slot, label, DashTheme.FontBody, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, RowInset, CountGutter);
        var count = _parts.Label(slot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Right, 0f, RowInset);

        var row = new Row(id, panel, name, count);
        _rows.Add(row);

        var button = slot.AttachComponent<Button>();
        // hand painted, no ColorDriver, the driver would own Panel.Color and refuse the selection write -xlinka
        button.HoverEntered += _ => row.SetHovered(true);
        button.HoverExited += _ => row.SetHovered(false);
        button.Clicked += (_, _) => Picked?.Invoke(id);
        row.Repaint();
    }

    public void SetCount(int id, int count)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].Id != id)
                continue;
            BrowserParts.SetText(_rows[i].Count, count > 0 ? count.ToString() : string.Empty);
            return;
        }
    }

    public void Select(int id)
    {
        _selected = id;
        for (int i = 0; i < _rows.Count; i++)
            _rows[i].SetSelected(_rows[i].Id == id);
    }

    public int Selected => _selected;

    private sealed class Row
    {
        public readonly int Id;
        public readonly Text Count;

        private readonly RoundedPanel _panel;
        private readonly Text _name;
        private bool _hovered;
        private bool _selected;

        public Row(int id, RoundedPanel panel, Text name, Text count)
        {
            Id = id;
            _panel = panel;
            _name = name;
            Count = count;
        }

        public void SetHovered(bool value)
        {
            if (_hovered == value)
                return;
            _hovered = value;
            Repaint();
        }

        public void SetSelected(bool value)
        {
            if (_selected == value)
                return;
            _selected = value;
            Repaint();
        }

        public void Repaint()
        {
            BrowserParts.SetColor(_panel.Color, _selected
                ? DashTheme.AccentSoft
                : _hovered ? DashTheme.SurfaceHover : color.Transparent);
            BrowserParts.SetColor(_name.Color, _selected ? DashTheme.Accent : DashTheme.TextDim);
            BrowserParts.SetColor(Count.Color, _selected ? DashTheme.Accent : DashTheme.TextMuted);
        }
    }
}
