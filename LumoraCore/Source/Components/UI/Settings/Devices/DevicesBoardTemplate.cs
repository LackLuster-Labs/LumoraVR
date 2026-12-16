// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Input.Worn;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the start page of Devices. it lays itself out, the page only gives it its width
internal sealed class DevicesBoardTemplate : ListingRowTemplate
{
    private const float MapWidth = 300f;
    private const float MapHeight = 372f;
    private const float MapTop = 14f;
    private const float MapCard = 415f;
    private const float Between = 14f;
    private const float Label = 22f;
    private const float EmptyTop = 14f;
    private const float EmptyLeft = 16f;
    private const float EmptyTitleHeight = 20f;
    // below this the picture goes under the lists
    private const float SideBySide = 760f;

    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;
    private readonly Action<string> _open;

    public DevicesBoardTemplate(SettingsFonts fonts, SettingsRowFit fit, Func<string, IAssetProvider<TextureAsset>?> icons, Action<string> open)
    {
        _fonts = fonts;
        _fit = fit;
        _icons = icons;
        _open = open;
    }

    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    private static WornDevices? Worn => Engine.Current?.InputInterface?.Worn;

    private static int ListOf(WornDevice device) => device.Kind switch
    {
        WornKind.Tracker => 1,
        WornKind.Gamepad or WornKind.Vehicle => 2,
        _ => 0,
    };

    private static bool HasBody(IReadOnlyList<WornDevice> devices)
    {
        foreach (var device in devices)
        {
            if (ListOf(device) < 2)
                return true;
        }
        return false;
    }

    private static string NoneHint => "Settings.Devices.None.Hint".AsLocale("Your headset, controllers, trackers, gamepads and flight or driving gear show up here").Resolve();

    private float EmptyHeight => EmptyTop * 2f + EmptyTitleHeight + 4f + _fit.Block(_fonts.Body, NoneHint, SettingsMetrics.HintSize, _fit.Width - EmptyLeft * 2f);

    private bool Wide => _fit.Width >= SideBySide;

    private float ListWidth(bool hasBody) => hasBody && Wide ? _fit.Width - MapWidth - Between : _fit.Width;

    public override float HeightFor(ListingItem item)
    {
        var devices = Worn?.All ?? Array.Empty<WornDevice>();
        if (devices.Count == 0)
            return EmptyHeight;
        bool hasBody = HasBody(devices);
        float width = ListWidth(hasBody), lists = 0f;
        Span<int> counts = stackalloc int[3];
        foreach (var device in devices)
        {
            counts[ListOf(device)]++;
            lists += WornRow.HeightFor(_fit, _fonts, device, width);
        }
        foreach (int count in counts)
            lists += count > 0 ? Label + Between : 0f;
        lists -= Between;
        return !hasBody ? lists : Wide ? MathF.Max(MapCard, lists) : lists + Between + MapCard;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var map = row.AddSlot("Map");
        map.AttachComponent<RectTransform>();
        map.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(map, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
        var top = new float2(0.5f, 1f);
        float half = MapHeight * BodyMap.Ratio * 0.5f;
        var area = SettingsUI.Child(map, "Body", top, top, new float2(-half, -(MapTop + MapHeight)), new float2(half, -MapTop));
        var body = new BodyMap(area, _fonts, _icons("body"), MapHeight);
        var caption = SettingsUI.Label(map, "Caption", _fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Center,
            float2.Zero, new float2(1f, 0f), new float2(12f, 8f), new float2(-12f, 26f), shrinkToFit: true);

        var empty = row.AddSlot("Empty");
        empty.AttachComponent<RectTransform>();
        SettingsUI.Panel(empty, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
        var emptyTitle = SettingsUI.Label(empty, "Title", _fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(EmptyLeft, -(EmptyTop + EmptyTitleHeight)), new float2(-EmptyLeft, -EmptyTop), shrinkToFit: true);
        var emptyLine = SettingsUI.Label(empty, "Line", _fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(EmptyLeft, 8f), new float2(-EmptyLeft, -(EmptyTop + EmptyTitleHeight + 4f)));
        emptyLine.WordWrap.Value = true;
        emptyLine.VerticalAlignment.Value = TextVerticalAlignment.Top;

        var made = new Board { Template = this, Map = map, Body = body, Caption = caption, Empty = empty, EmptyTitle = emptyTitle, EmptyLine = emptyLine };
        for (int i = 0; i < made.Labels.Length; i++)
        {
            made.Labels[i] = SettingsUI.Label(row, "Section " + i, _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero, shrinkToFit: true);
        }
        body.Pointed = made.Point;
        body.Pressed = made.Press;
        return made;
    }

    private sealed class Board : ListingRow
    {
        public required DevicesBoardTemplate Template;
        public required Slot Map;
        public required BodyMap Body;
        public required Text Caption;
        public required Slot Empty;
        public required Text EmptyTitle;
        public required Text EmptyLine;
        public readonly Text[] Labels = new Text[3];

        private static readonly LocaleText[] Titles =
        {
            "Settings.Devices.Section.OnYou".AsLocale("On you"),
            "Settings.Devices.Section.Trackers".AsLocale("Body trackers"),
            "Settings.Devices.Section.Gear".AsLocale("Gamepads and gear"),
        };

        private readonly List<WornRow> _rows = new();
        private string? _pointed;
        private string? _shownPointed;
        private int _seen = -1, _measures = -1;
        private float _width;
        private string? _language;
        private float _tall;

        public void Point(string key, bool on)
        {
            if (on)
                _pointed = key;
            else if (_pointed == key)
                _pointed = null;
            if (Item != null)
                Bind(Item);
        }

        public void Press(string key)
        {
            if (Worn?.Find(key) is { Kind: WornKind.Tracker })
                Template._open(key);
        }

        public override void Bind(ListingItem item)
        {
            var worn = Worn;
            if (worn == null)
                return;
            string language = LocaleManager.CurrentLocale;
            if (_seen == worn.Version && _width == Template._fit.Width && _measures == Template._fit.Measures && _shownPointed == _pointed && ReferenceEquals(_language, language))
                return;
            _seen = worn.Version;
            _width = Template._fit.Width;
            _measures = Template._fit.Measures;
            _shownPointed = _pointed;
            _language = language;
            Arrange(worn.All);
        }

        private void Arrange(IReadOnlyList<WornDevice> devices)
        {
            bool none = devices.Count == 0;
            bool hasBody = HasBody(devices);
            bool wide = Template.Wide;
            ListingStyle.SetActive(Empty, none);
            ListingStyle.SetActive(Map, hasBody);
            if (none)
            {
                SettingsUI.Place(Empty, 0f, 0f, _width, Template.EmptyHeight);
                ListingStyle.SetText(EmptyTitle, "Settings.Devices.None".AsLocale("Nothing connected").Resolve());
                ListingStyle.SetText(EmptyLine, NoneHint);
            }
            if (hasBody)
            {
                ListingStyle.SetText(Caption, "Settings.Devices.Map".AsLocale("Where each one sits on you").Resolve());
                Body.Show(devices, trackersOnly: false, rings: AnyTracker(devices));
                Body.Light(_pointed);
            }
            float left = hasBody && wide ? MapWidth + Between : 0f;
            float width = Template.ListWidth(hasBody);
            float top = 0f;
            int used = 0;
            for (int list = 0; list < 3; list++)
            {
                int count = 0;
                foreach (var device in devices)
                    count += ListOf(device) == list ? 1 : 0;
                ListingStyle.SetActive(Labels[list].Slot, count > 0);
                if (count == 0)
                    continue;
                SettingsUI.Place(Labels[list].Slot, left + 2f, top - 4f, width - 4f, Label - 1f);
                ListingStyle.SetText(Labels[list], Titles[list].Resolve());
                top += Label;
                int at = 0;
                foreach (var device in devices)
                {
                    if (ListOf(device) != list)
                        continue;
                    if (used == _rows.Count)
                        _rows.Add(MakeRow());
                    var row = _rows[used++];
                    ListingStyle.SetActive(row.Slot, true);
                    float height = WornRow.HeightFor(Template._fit, Template._fonts, device, width);
                    SettingsUI.Place(row.Slot, left, top, width, height);
                    row.Edges(at == 0, at == count - 1);
                    row.Show(device, width, device.Key == _pointed);
                    top += height;
                    at++;
                }
                top += Between;
            }
            for (int i = used; i < _rows.Count; i++)
                ListingStyle.SetActive(_rows[i].Slot, false);
            if (hasBody)
                SettingsUI.Place(Map, 0f, wide ? 0f : top, wide ? MapWidth : _width, MapCard);
            if (_tall > 0f && _tall != top)
                Template._fit.MarkStale();
            _tall = top;
        }

        private static bool AnyTracker(IReadOnlyList<WornDevice> devices)
        {
            foreach (var device in devices)
            {
                if (device.Kind == WornKind.Tracker)
                    return true;
            }
            return false;
        }

        private WornRow MakeRow()
        {
            var slot = Slot.AddSlot("Row " + _rows.Count);
            slot.AttachComponent<RectTransform>();
            slot.AttachComponent<DrawBatchRoot>();
            return new WornRow(slot, Template._fonts, Template._fit, Template._icons) { Pointed = Point, Pressed = Press };
        }
    }
}
