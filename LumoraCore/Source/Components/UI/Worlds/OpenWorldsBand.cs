// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// the worlds open on this machine as one slim row at the top of the front page. you can be in several at once and
// thats easy to miss, so it is always the first thing on the page. a press goes there, the cross closes one, More
// lists them all - xlinka
internal sealed class OpenWorldsBand
{
    public const float Height = 44f;
    private const float TileWidth = 236f;
    private const float CloseSize = 24f;

    private static readonly LocaleText Heading = "Worlds.OpenBand.Heading".AsLocale("You're in");

    public readonly Slot Root;
    public Action<string>? Open;
    public Action? ShowAll;

    private readonly BrowserParts _parts;
    private readonly Slot _row;
    private readonly List<Tile> _tiles = new();
    private readonly PillButton _more;
    private int _columns = 3;

    public OpenWorldsBand(BrowserParts parts, Slot parent)
    {
        _parts = parts;
        Root = parent.AddSlot("OpenBand");
        Root.AttachComponent<RectTransform>();
        Root.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(Root, Height);
        var row = Root.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = DashTheme.Gap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = true;

        var headSlot = Root.AddSlot("Heading");
        headSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(headSlot, 76f, Height);
        LocaleTextRegistry.Bind(parts.Label(headSlot, Heading.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), Heading);

        _row = Root.AddSlot("Tiles");
        _row.AttachComponent<RectTransform>();
        BrowserParts.Flex(_row, 1f, 1f);
        var tiles = _row.AttachComponent<HorizontalLayout>();
        tiles.Spacing.Value = DashTheme.Gap;
        tiles.StretchWidth.Value = false;
        tiles.StretchHeight.Value = true;

        _more = parts.AddButton(Root, "+0", 56f, Height, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.TextDim, BrowserParts.Weight.Semibold, () => ShowAll?.Invoke());
        _more.SetActive(false);
    }

    public sealed class Entry
    {
        public string Key = string.Empty;
        public string Name = string.Empty;
        public string Meta = string.Empty;
        public bool Current;
        public WorldMode Mode;
        public Action? Close;
    }

    public static int ColumnsFor(float width) => System.Math.Max(1, (int)((width - 76f - 56f - DashTheme.Gap * 2f) / (TileWidth + DashTheme.Gap)));

    // true when tiles came or went
    public bool Apply(IReadOnlyList<Entry> entries, int columns)
    {
        bool structural = false;
        _columns = System.Math.Max(1, columns);
        int shown = System.Math.Min(entries.Count, _columns);
        while (_tiles.Count < shown)
        {
            _tiles.Add(new Tile(_parts, _row, this));
            structural = true;
        }
        for (int i = 0; i < _tiles.Count; i++)
        {
            bool on = i < shown;
            if (_tiles[i].Root.ActiveSelf.Value != on)
            {
                _tiles[i].Root.ActiveSelf.Value = on;
                structural = true;
            }
            if (on)
                _tiles[i].Apply(entries[i]);
        }
        int rest = entries.Count - shown;
        _more.SetActive(rest > 0);
        if (rest > 0)
            _more.SetLabel("+" + rest);
        return structural;
    }

    private sealed class Tile
    {
        public readonly Slot Root;
        private readonly RoundedPanel _panel;
        private readonly RoundedPanel _dot;
        private readonly Text _name;
        private readonly Text _meta;
        private readonly PillButton _close;
        private string _key = string.Empty;
        private Action? _closeAction;

        public Tile(BrowserParts parts, Slot parent, OpenWorldsBand band)
        {
            Root = parent.AddSlot("Open");
            Root.AttachComponent<RectTransform>();
            BrowserParts.Size(Root, TileWidth, Height);
            _panel = BrowserParts.Panel(Root, DashTheme.Surface, DashTheme.RadiusControl, DashTheme.Outline);
            var button = Root.AttachComponent<Button>();
            button.Clicked += (_, _) => band.Open?.Invoke(_key);
            var wash = button.AddStateTint(_panel.Color, DashTheme.Surface, TintBlend.Replace);
            wash.HoverColor.Value = DashTheme.SurfaceHover;
            wash.PushedColor.Value = DashTheme.SurfacePressed;
            wash.DisabledColor.Value = DashTheme.Surface;

            var dot = Root.AddSlot("Dot");
            var dotRect = dot.AttachComponent<RectTransform>();
            dotRect.AnchorMin.Value = new float2(0f, 0.5f);
            dotRect.AnchorMax.Value = new float2(0f, 0.5f);
            dotRect.OffsetMin.Value = new float2(12f, -4f);
            dotRect.OffsetMax.Value = new float2(20f, 4f);
            _dot = BrowserParts.Panel(dot, color.Transparent, 4f);

            var nameSlot = Root.AddSlot("Name");
            var nameRect = nameSlot.AttachComponent<RectTransform>();
            BrowserParts.PinTop(nameRect, 4f, 20f);
            nameRect.OffsetMin.Value = new float2(28f, nameRect.OffsetMin.Value.y);
            nameRect.OffsetMax.Value = new float2(-(CloseSize + 12f), nameRect.OffsetMax.Value.y);
            _name = parts.Label(nameSlot, string.Empty, DashTheme.FontSmall, DashTheme.Text, BrowserParts.Weight.Semibold);

            var metaSlot = Root.AddSlot("Meta");
            var metaRect = metaSlot.AttachComponent<RectTransform>();
            BrowserParts.PinBottom(metaRect, 4f, 18f);
            metaRect.OffsetMin.Value = new float2(28f, metaRect.OffsetMin.Value.y);
            metaRect.OffsetMax.Value = new float2(-(CloseSize + 12f), metaRect.OffsetMax.Value.y);
            _meta = parts.Label(metaSlot, string.Empty, DashTheme.FontLabel, DashTheme.TextDim, BrowserParts.Weight.Regular);

            _close = parts.AddButton(Root, "×", CloseSize, CloseSize, DashTheme.Field, DashTheme.Negative, DashTheme.NegativeHover,
                DashTheme.Negative, BrowserParts.Weight.Bold, () => _closeAction?.Invoke(), radius: 6f);
            _close.Root.Name.Value = "CloseWorld";
            _close.Text.Size.Value = 18f;
            var closeRect = _close.Root.GetComponent<RectTransform>()!;
            closeRect.AnchorMin.Value = new float2(1f, 0.5f);
            closeRect.AnchorMax.Value = new float2(1f, 0.5f);
            closeRect.OffsetMin.Value = new float2(-(CloseSize + 10f), -CloseSize * 0.5f);
            closeRect.OffsetMax.Value = new float2(-10f, CloseSize * 0.5f);
        }

        public void Apply(Entry entry)
        {
            _key = entry.Key;
            _closeAction = entry.Close;
            BrowserParts.SetText(_name, BrowserParts.Truncate(entry.Name, 28));
            BrowserParts.SetText(_meta, BrowserParts.Truncate(entry.Meta, 36));
            var tint = DashTheme.ModeTint(entry.Mode);
            BrowserParts.SetColor(_dot.Color, entry.Current ? DashTheme.Positive : new color(tint.r, tint.g, tint.b, 0.6f));
            BrowserParts.SetOutline(_panel, entry.Current ? DashTheme.Positive.WithAlpha(0.6f) : DashTheme.Outline,
                entry.Current ? 1.5f : DashTheme.OutlineWidth);
            _close.SetActive(entry.Close != null);
        }
    }
}
