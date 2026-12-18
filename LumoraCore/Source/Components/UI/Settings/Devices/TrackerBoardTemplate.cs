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

internal sealed class TrackerBoardTemplate : ListingRowTemplate
{
    private const float MapWidth = 270f;
    private const float MapHeight = 330f;
    private const float MapTop = 12f;
    private const float ButtonHeight = 34f;
    private const float Side = 12f;
    private const float Between = 14f;
    private const float Label = 30f;
    private const float SideBySide = 770f;
    private const float WhichHeight = 24f;
    private const float WhichWords = 12.5f;
    private const float EmptyLeft = 16f;

    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;
    private readonly SettingsScreen _screen;

    public TrackerBoardTemplate(SettingsFonts fonts, SettingsRowFit fit, Func<string, IAssetProvider<TextureAsset>?> icons, SettingsScreen screen)
    {
        _fonts = fonts;
        _fit = fit;
        _icons = icons;
        _screen = screen;
    }

    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    private bool Wide => _fit.Width >= SideBySide;
    private float ListWidth => Wide ? _fit.Width - MapWidth - Between : _fit.Width;

    private float WordsHeight(string words)
        => words.Length == 0 ? 0f : _fit.Block(_fonts.Body, words, SettingsMetrics.HintSize, (Wide ? MapWidth : _fit.Width) - Side * 2f) + 8f;

    private float MapCard(string words) => MapTop + MapHeight + 8f + ButtonHeight + WordsHeight(words) + 12f;

    private float EmptyHeight(string words)
        => MathF.Max(64f, 20f + _fit.Block(_fonts.Body, words, SettingsMetrics.HintSize, ListWidth - EmptyLeft * 2f) + 30f);

    private static IEnumerable<WornDevice> Trackers()
    {
        var all = Engine.Current?.InputInterface?.Worn.All;
        if (all == null)
            yield break;
        foreach (var device in all)
        {
            if (device.Kind == WornKind.Tracker)
                yield return device;
        }
    }

    // the headset and both hands, on the map with the trackers and listed under them with their battery
    private static IEnumerable<WornDevice> Held()
    {
        var all = Engine.Current?.InputInterface?.Worn.All;
        if (all == null)
            yield break;
        foreach (var device in all)
        {
            if (device.Kind != WornKind.Tracker && BodyMap.Shows(device))
                yield return device;
        }
    }

    private float ListHeight()
    {
        float height = 0f;
        foreach (var device in Trackers())
            height += TrackerRow.HeightFor(_fit, _fonts, device, _screen.TrackerNote(device.Key), ListWidth, _screen.OpenedTracker == device.Key);
        float held = 0f;
        foreach (var device in Held())
            held += WornRow.HeightFor(_fit, _fonts, device, ListWidth);
        return Label + (height > 0f ? height : EmptyHeight(NoneHint)) + (held > 0f ? Between + Label + held : 0f);
    }

    // a standalone headset has no SteamVR to give roles in
    private static string NoneHint
    {
        get
        {
            string hint = "Settings.Devices.Tracker.None.Hint".AsLocale("Switch on where they come from further down").Resolve();
            return Engine.IsMobilePlatform ? hint
                : hint + " " + "Settings.Devices.Tracker.None.Roles".AsLocale("Trackers in SteamVR need a role there first: Settings, Controllers, Manage Trackers.").Resolve();
        }
    }

    public override float HeightFor(ListingItem item)
    {
        float map = MapCard(_screen.CalibrationWords);
        return Wide ? MathF.Max(map, ListHeight()) : map + Between + ListHeight();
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
        var calibrateSlot = SettingsUI.Child(map, "Calibrate", top, top, float2.Zero, float2.Zero);
        var made = new Board { Template = this, Map = map, Body = body };
        made.Calibrate = new WornButton(calibrateSlot, _fonts.Medium, _icons("pose"), () => _screen.PressCalibrate());
        made.Words = SettingsUI.Label(map, "Words", _fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        made.Words.WordWrap.Value = true;
        made.Words.VerticalAlignment.Value = TextVerticalAlignment.Top;

        made.Title = SettingsUI.Label(row, "Section", _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero, shrinkToFit: true);
        made.HeldTitle = SettingsUI.Label(row, "Section held", _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero, shrinkToFit: true);
        var which = SettingsUI.Child(row, "Which", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        which.AttachComponent<DrawBatchRoot>();
        made.Which = SettingsChip.Build(which, _fonts.Medium, WhichWords, 7f);
        made.Which.Button.Clicked += (_, _) => _screen.AskWhichTracker();

        var empty = SettingsUI.Child(row, "Empty", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(empty, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
        made.Empty = empty;
        made.EmptyTitle = SettingsUI.Label(empty, "Title", _fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(EmptyLeft, -32f), new float2(-EmptyLeft, -12f), shrinkToFit: true);
        made.EmptyLine = SettingsUI.Label(empty, "Line", _fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(EmptyLeft, 8f), new float2(-EmptyLeft, -34f));
        made.EmptyLine.WordWrap.Value = true;
        made.EmptyLine.VerticalAlignment.Value = TextVerticalAlignment.Top;
        body.Pointed = made.Point;
        body.Pressed = made.Press;
        return made;
    }

    private sealed class Board : ListingRow
    {
        public required TrackerBoardTemplate Template;
        public required Slot Map;
        public required BodyMap Body;
        public WornButton Calibrate = null!;
        public Text Words = null!, Title = null!, HeldTitle = null!, EmptyTitle = null!, EmptyLine = null!;
        public SettingsChip Which = null!;
        public Slot Empty = null!;

        private readonly List<TrackerRow> _rows = new();
        private readonly List<WornRow> _held = new();
        private string? _pointed;
        private int _seen = -1, _asked = -1, _measures = -1;
        private string? _lit, _opened, _language;
        private float _width;
        private string _words = "?";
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

        // only a tracker opens, the headset and the hands have nothing to set here
        public void Press(string key)
        {
            if (Engine.Current?.InputInterface?.Worn.Find(key) is { Kind: WornKind.Tracker })
                Template._screen.OpenTracker(key);
        }

        public override void Bind(ListingItem item)
        {
            var worn = Engine.Current?.InputInterface?.Worn;
            if (worn == null)
                return;
            var screen = Template._screen;
            worn.Watch();
            string? lit = screen.LitTracker(_pointed);
            string language = LocaleManager.CurrentLocale;
            string words = screen.CalibrationWords;
            float width = Template._fit.Width;
            if (_seen == worn.Version && _asked == screen.TrackerBoardVersion && _lit == lit && _opened == screen.OpenedTracker
                && _width == width && _measures == Template._fit.Measures && _words == words && ReferenceEquals(_language, language))
                return;
            if (_words != words && _words != "?" && Template.WordsHeight(_words) != Template.WordsHeight(words))
                Template._fit.MarkStale();
            _seen = worn.Version;
            _asked = screen.TrackerBoardVersion;
            _lit = lit;
            _opened = screen.OpenedTracker;
            _width = width;
            _measures = Template._fit.Measures;
            _words = words;
            _language = language;
            Arrange(worn);
        }

        private void Arrange(WornDevices worn)
        {
            var screen = Template._screen;
            bool wide = Template.Wide;
            float mapWidth = wide ? MapWidth : _width;
            float mapHeight = Template.MapCard(_words);
            Body.Show(worn.All, rings: true);
            Body.Light(_lit);

            string press = screen.CalibrationButton;
            float button = MathF.Min(mapWidth - Side * 2f, WornButton.WidthFor(press, Template._fit, Template._fonts));
            float top = MapTop + MapHeight + 8f;
            SettingsUI.Place(Calibrate.Slot, (mapWidth - button) * 0.5f, top, button, ButtonHeight);
            Calibrate.Show(press, screen.CanCalibrate);
            ListingStyle.SetActive(Words.Slot, _words.Length > 0);
            SettingsUI.Place(Words.Slot, Side, top + ButtonHeight + 8f, mapWidth - Side * 2f, Template.WordsHeight(_words));
            ListingStyle.SetText(Words, _words);

            float left = wide ? MapWidth + Between : 0f;
            float width = Template.ListWidth;
            top = 0f;
            bool any = false;
            foreach (var _ in Trackers())
            {
                any = true;
                break;
            }
            ListingStyle.SetText(Title, "Settings.Devices.Section.YourTrackers".AsLocale("Your trackers").Resolve());
            ListingStyle.SetActive(Which.Slot, any);
            bool asking = screen.AskingWhich;
            string ask = (asking ? "Settings.Devices.Which.Waiting".AsLocale("Shake one now") : "Settings.Devices.Which".AsLocale("Which one is which?")).Resolve();
            float which = MathF.Min(Template._fit.MeasureWidth(Template._fonts.Medium, ask, WhichWords) + 26f, width * 0.6f);
            SettingsUI.Place(Title.Slot, left + 2f, top, width - which - 10f, WhichHeight);
            SettingsUI.Place(Which.Slot, left + width - which, top, which, WhichHeight);
            ListingStyle.SetText(Which.Text, ask);
            Which.SetPaint(asking ? BigPaint.Soft(DashTheme.Accent) : DashTheme.Surface, asking ? BigPaint.Soft(DashTheme.Accent, true) : DashTheme.SurfaceHover,
                asking ? BigPaint.SoftRim(DashTheme.Accent) : BigPaint.CardRim, asking ? DashTheme.Text : BigPaint.RowWord);
            top += Label;

            ListingStyle.SetActive(Empty, !any);
            if (!any)
            {
                string hint = NoneHint;
                SettingsUI.Place(Empty, left, top, width, Template.EmptyHeight(hint));
                ListingStyle.SetText(EmptyTitle, "Settings.Devices.Tracker.None".AsLocale("No trackers yet").Resolve());
                ListingStyle.SetText(EmptyLine, hint);
            }

            int count = 0;
            foreach (var _ in Trackers())
                count++;
            int used = 0;
            foreach (var device in Trackers())
            {
                if (used == _rows.Count)
                    _rows.Add(MakeRow());
                var row = _rows[used];
                bool open = screen.OpenedTracker == device.Key;
                string note = screen.TrackerNote(device.Key);
                float height = TrackerRow.HeightFor(Template._fit, Template._fonts, device, note, width, open);
                ListingStyle.SetActive(row.Slot, true);
                SettingsUI.Place(row.Slot, left, top, width, height);
                row.Edges(used == 0, used == count - 1);
                row.Show(device, width, open, device.Key == _lit, screen.SureToForget(device.Key), note);
                top += height;
                used++;
            }
            for (int i = used; i < _rows.Count; i++)
            {
                _rows[i].Drop();
                ListingStyle.SetActive(_rows[i].Slot, false);
            }
            if (!any)
                top += Template.EmptyHeight(NoneHint);
            top = ArrangeHeld(left, width, top);
            SettingsUI.Place(Map, 0f, wide ? 0f : top + Between, mapWidth, mapHeight);
            if (_tall > 0f && _tall != top)
                Template._fit.MarkStale();
            _tall = top;
        }

        // the start pages own rows under the start pages own section words
        private float ArrangeHeld(float left, float width, float top)
        {
            int count = 0;
            foreach (var _ in Held())
                count++;
            ListingStyle.SetActive(HeldTitle.Slot, count > 0);
            int used = 0;
            if (count > 0)
            {
                top += Between;
                SettingsUI.Place(HeldTitle.Slot, left + 2f, top, width - 4f, WhichHeight);
                ListingStyle.SetText(HeldTitle, "Settings.Devices.Section.OnYou".AsLocale("On you").Resolve());
                top += Label;
                foreach (var device in Held())
                {
                    if (used == _held.Count)
                        _held.Add(MakeHeldRow());
                    var row = _held[used];
                    float height = WornRow.HeightFor(Template._fit, Template._fonts, device, width);
                    ListingStyle.SetActive(row.Slot, true);
                    SettingsUI.Place(row.Slot, left, top, width, height);
                    row.Edges(used == 0, used == count - 1);
                    row.Show(device, width, device.Key == _lit);
                    top += height;
                    used++;
                }
            }
            for (int i = used; i < _held.Count; i++)
                ListingStyle.SetActive(_held[i].Slot, false);
            return top;
        }

        private WornRow MakeHeldRow()
        {
            var slot = Slot.AddSlot("Held " + _held.Count);
            slot.AttachComponent<RectTransform>();
            slot.AttachComponent<DrawBatchRoot>();
            return new WornRow(slot, Template._fonts, Template._fit, Template._icons) { Pointed = Point };
        }

        private TrackerRow MakeRow()
        {
            var slot = Slot.AddSlot("Row " + _rows.Count);
            slot.AttachComponent<RectTransform>();
            slot.AttachComponent<DrawBatchRoot>();
            return new TrackerRow(slot, Template._fonts, Template._fit, Template._screen, Template._icons) { Pointed = Point };
        }

        public override void Unbind()
        {
            foreach (var row in _rows)
                row.Drop();
            _seen = -1;
        }
    }
}
