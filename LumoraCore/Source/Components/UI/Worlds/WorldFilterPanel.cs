// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldFilterPanel
{
    private const float Pad = 14f;
    private const float WordWidth = 118f;
    private const float StackUnder = 560f;
    private const float RowGap = 12f;

    private static readonly LocaleText SortLabel = "Worlds.Search.Sort".AsLocale("Sort by");
    private static readonly LocaleText ShowLabel = "Worlds.Search.Show".AsLocale("Only show");
    private static readonly LocaleText ModeLabel = "Worlds.Search.Mode".AsLocale("Mode");
    private static readonly LocaleText ForLabel = "Worlds.Search.For".AsLocale("What it's for");
    private static readonly LocaleText LeaveOutLabel = "Worlds.Search.LeaveOut".AsLocale("Leave out");
    private static readonly LocaleText AnyWord = "Worlds.Search.Any".AsLocale("Any");
    public static readonly LocaleText Open = "Worlds.Filters".AsLocale("Filters");
    public static readonly LocaleText ClearAll = "Worlds.Filters.Clear".AsLocale("Clear filters");
    public static LocaleText OpenWith(int count) => "Worlds.Filters.Count".AsLocale("Filters, {0}", count);
    private static LocaleText Without(string label) => "Worlds.Filters.Without".AsLocale("without {0}", label);

    public static LocaleText SortWord(SearchSort sort) => sort switch
    {
        SearchSort.People => "Worlds.Sort.People".AsLocale("Most people now"),
        SearchSort.New => "Worlds.Sort.New".AsLocale("New"),
        SearchSort.Updated => "Worlds.Sort.Updated".AsLocale("Recently updated"),
        SearchSort.Random => "Worlds.Sort.Random".AsLocale("Surprise me"),
        _ => "Worlds.Sort.Popular".AsLocale("Popular lately"),
    };

    public static LocaleText ShowWord(SearchShow show) => show switch
    {
        SearchShow.Friends => "Worlds.Show.Friends".AsLocale("Friends there"),
        SearchShow.Space => "Worlds.Show.Space".AsLocale("Has room"),
        SearchShow.Standalone => "Worlds.Show.Standalone".AsLocale("Works on standalone"),
        SearchShow.Lan => "Worlds.Show.Lan".AsLocale("On this network"),
        SearchShow.Hosting => "Worlds.Show.Hosting".AsLocale("Hosted by me"),
        SearchShow.Groups => "Worlds.Show.Groups".AsLocale("My groups"),
        _ => "Worlds.Show.Featured".AsLocale("Featured"),
    };

    public static string Describe(WorldFilter filter)
    {
        var words = new List<string>();
        if (filter.Picked is { } sort)
            words.Add(SortWord(sort).Resolve());
        foreach (var show in filter.Show)
            words.Add(ShowWord(show).Resolve());
        if (filter.Mode is { } mode)
            words.Add(WorldsLocale.Mode(mode).Resolve());
        if (filter.Category.Length > 0)
            words.Add(WorldBrowsingWords.Category(filter.Category));
        foreach (var label in filter.LeftOut)
            words.Add(Without(WorldBrowsingWords.Label(label)).Resolve());
        return string.Join(", ", words);
    }

    private sealed class Row
    {
        public Text Head = null!;
        public readonly List<(PickChip Chip, Func<bool> On, Func<string> Word)> Chips = new();
    }

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly WorldFilter _filter;
    private readonly Action _changed;
    private readonly BigPane _pane;
    private readonly List<Row> _rows = new();
    private readonly BigAction _clear;

    public IEnumerable<PickChip> Chips
    {
        get
        {
            foreach (var row in _rows)
            {
                foreach (var (chip, _, _) in row.Chips)
                    yield return chip;
            }
        }
    }

    public Slot ClearSlot => _clear.Slot;

    // the order the shown list has when none is picked
    public SearchSort? Natural = SearchSort.People;

    public WorldFilterPanel(Dashboard dash, Slot host, WorldFilter filter, Action changed)
    {
        Slot = host;
        _dash = dash;
        _filter = filter;
        _changed = changed;
        host.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _pane = new BigPane(SettingsUI.Fill(host, "Rows", Pad, 0f, Pad, 0f));

        var sort = AddRow(SortLabel);
        foreach (SearchSort value in Enum.GetValues<SearchSort>())
            Add(sort, value.ToString(), () => SortWord(value).Resolve(), () => (_filter.Picked ?? Natural) == value, () => _filter.Picked = _filter.Picked == value ? null : value);
        var show = AddRow(ShowLabel);
        foreach (SearchShow value in Enum.GetValues<SearchShow>())
            Add(show, value.ToString(), () => ShowWord(value).Resolve(), () => _filter.Show.Contains(value), () => _filter.Toggle(value));
        var mode = AddRow(ModeLabel);
        Add(mode, "Any", () => AnyWord.Resolve(), () => _filter.Mode == null, () => _filter.Mode = null);
        foreach (WorldMode value in Enum.GetValues<WorldMode>())
            Add(mode, value.ToString(), () => WorldsLocale.Mode(value).Resolve(), () => _filter.Mode == value, () => _filter.Mode = value);
        var purpose = AddRow(ForLabel);
        Add(purpose, "Any", () => AnyWord.Resolve(), () => _filter.Category.Length == 0, () => _filter.Category = string.Empty);
        foreach (var id in SessionCategories.All)
            Add(purpose, id, () => WorldBrowsingWords.Category(id), () => _filter.Category == id, () => _filter.Category = id);
        var leave = AddRow(LeaveOutLabel);
        foreach (var id in WorldLabels.All)
            Add(leave, id, () => WorldBrowsingWords.Label(id), () => _filter.LeftOut.Contains(id), () => _filter.Leave(id));
        _clear = new BigAction(dash, SettingsUI.Child(_pane.Content, "Clear", float2.Zero, float2.Zero, float2.Zero, float2.Zero), "undo", ClearAll,
            DashTheme.TextDim, BigAction.Look.Plain, () => { _filter.Clear(); _changed(); }, centred: true);
        Paint();
    }

    private Row AddRow(in LocaleText head)
    {
        var label = SettingsUI.Label(_pane.Content, "Head", _dash.FontSemibold.Target ?? _dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero).Shrinks();
        label.HitTarget.Value = false;
        LocaleTextRegistry.Bind(label, head);
        var row = new Row { Head = label };
        _rows.Add(row);
        return row;
    }

    private void Add(Row row, string name, Func<string> word, Func<bool> on, Action pick)
        => row.Chips.Add((new PickChip(_dash, _pane.Content, name, word(), ActionColour.Of(ActionColour.Worlds), () => { pick(); _changed(); }), on, word));

    public void Paint()
    {
        foreach (var row in _rows)
        {
            foreach (var (chip, on, word) in row.Chips)
            {
                chip.SetWord(word());
                chip.Pick(on());
            }
        }
        _clear.SetAvailable(_filter.Any);
    }

    // most = the height the page can spare, the rest scrolls inside. returns the height it took
    public float Layout(float width, float most)
    {
        float inner = width - Pad * 2f;
        bool stacked = width < StackUnder;
        float y = Pad;
        float clear = MathF.Min(inner, MathF.Ceiling(BigAction.WidthFor(_clear.Word)) + 8f);
        SettingsUI.Place(_clear.Slot, inner - clear, stacked ? y - 6f : y - 1f, clear, PickChip.Height + 2f);
        foreach (var row in _rows)
        {
            bool first = ReferenceEquals(row, _rows[0]);
            SettingsUI.Place(row.Head.Slot, 0f, y, stacked ? first ? inner - clear - 8f : inner : WordWidth - 8f, stacked ? 18f : PickChip.Height);
            if (stacked)
                y += first ? 28f : 22f;
            float left = stacked ? 0f : WordWidth;
            y += PickChip.Flow(Only(row), left, y, inner - left - (first && !stacked ? clear + 12f : 0f)) + RowGap;
        }
        y += Pad - RowGap;
        float height = MathF.Min(most, y);
        _pane.SetHeight(y, height);
        return height;
    }

    private static IEnumerable<PickChip> Only(Row row)
    {
        foreach (var (chip, _, _) in row.Chips)
            yield return chip;
    }
}
