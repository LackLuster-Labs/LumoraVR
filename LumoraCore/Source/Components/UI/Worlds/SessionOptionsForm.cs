// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

// the part of starting a session that is the same whatever is being started, who may come in, each choice with its
// one-line meaning, a line about it, its language, what it's for, up to three moods, where it runs and how many fit.
// choices carry over to the next session started in this run, Reset puts the defaults back -xlinka
internal sealed class SessionOptionsForm
{
    private const float LabelHeight = 18f;
    private const float PillGap = 6f;
    private const float AccessRowHeight = 30f;
    private const int MinUsers = 1;
    private const int MostUsers = 64;
    private const int DefaultUsers = 16;
    private const int DescriptionLength = 512;

    private static readonly LocaleText LabelAccess = "Worlds.HostAs.Access".AsLocale("WHO CAN JOIN");
    private static readonly LocaleText LabelDescription = "Worlds.Sheet.Description".AsLocale("ABOUT THIS SESSION");
    private static readonly LocaleText DescriptionHint = "Worlds.Sheet.Description.Hint".AsLocale("A line people read before they join (optional)");
    private static readonly LocaleText LabelLanguage = "Worlds.Sheet.Language".AsLocale("LANGUAGE SPOKEN");
    private static readonly LocaleText LabelCategory = "Worlds.Sheet.Category".AsLocale("WHAT IT'S FOR");
    private static readonly LocaleText LabelMood = "Worlds.Sheet.Mood".AsLocale("MOOD · UP TO 3");
    private static readonly LocaleText LabelRegion = "Worlds.Sheet.Region".AsLocale("WHERE IT RUNS");
    private static readonly LocaleText LabelMax = "Worlds.HostAs.Max".AsLocale("MAX USERS");
    private static readonly LocaleText NotSaid = "Worlds.Sheet.NotSaid".AsLocale("Not set");
    private static readonly LocaleText MoreLanguages = "Worlds.Sheet.MoreLanguages".AsLocale("More languages");
    private static readonly LocaleText FewerLanguages = "Worlds.Sheet.FewerLanguages".AsLocale("Fewer");
    private static readonly LocaleText RegionMeasuring = "Worlds.Sheet.Region.Measuring".AsLocale("Measuring…");
    private static readonly LocaleText RegionNone = "Worlds.Sheet.Region.None".AsLocale("No relay listed yet, the session runs from your own connection.");
    private static readonly LocaleText ResetLabel = "Worlds.Sheet.Reset".AsLocale("Reset choices");

    private static LocaleText RegionAuto(string region, string ping) => "Worlds.Sheet.Region.Auto".AsLocale("Nearest · {0} {1}", region, ping);
    private static LocaleText RegionPick(string region, string ping) => "Worlds.Sheet.Region.Pick".AsLocale("{0} {1}", region, ping);
    private static LocaleText Ms(int ms) => "Worlds.Sheet.Ms".AsLocale("{0} ms", ms);

    // the few languages shown before More, the person's own first
    private static readonly string[] FirstLanguages = { "en", "de", "fr", "es", "pt", "ja" };

    // what the last sheet ended on, for the next one in this run
    private sealed class Memory
    {
        public World.WorldAccessLevel? Access;
        public string Language = SessionLanguages.FromSystem() ?? string.Empty;
        public string Category = string.Empty;
        public List<string> Moods = new();
        public string? Region;
        public int MaxUsers = DefaultUsers;
    }

    private static readonly Memory Kept = new();

    public readonly Slot Root;

    private readonly BrowserParts _parts;
    private readonly Action _dirty;
    private readonly List<(World.WorldAccessLevel Level, PillButton Pill, Text Hint)> _access = new();
    private readonly TextInput _description;
    private readonly List<(string Code, PillButton Pill)> _languages = new();
    private readonly PillButton _moreLanguages;
    private readonly HashSet<PillButton> _extraLanguages = new();
    private readonly List<(string Id, PillButton Pill)> _categories = new();
    private readonly List<(string Id, PillButton Pill)> _moods = new();
    private readonly Slot _regionRow;
    private readonly Text _regionNote;
    private readonly List<(string? Region, PillButton Pill)> _regions = new();
    private readonly Slider _slider;
    private readonly Text _maxValue;
    private readonly MatureSwitchRow _mature;
    private readonly Slot _accessSlot;
    // never a real signature, so the first tick always draws the regions or says there are none
    private const string RegionsUnread = "(unread)";
    private string _regionKey = RegionsUnread;
    private bool _allLanguages;

    public World.WorldAccessLevel Access { get; private set; } = EngineSettings.DefaultJoinLevel;
    public string Language { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public readonly List<string> Moods = new();
    // null = the nearest region
    public string? Region { get; private set; }
    public int MaxUsers { get; private set; } = DefaultUsers;
    public bool Mature => _mature.Value && !_mature.Locked;
    public string Description => _description.Text.Value?.Trim() ?? string.Empty;
    public MatureSwitchRow MatureRow => _mature;

    public SessionOptionsForm(BrowserParts parts, Slot form, Action dirty)
    {
        _parts = parts;
        _dirty = dirty;
        Root = form;

        Label(form, "DescriptionLabel", LabelDescription);
        var descriptionRow = form.AddSlot("Description");
        descriptionRow.AttachComponent<RectTransform>();
        descriptionRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(descriptionRow, 52f);
        _description = DashTextField.AttachChat(descriptionRow, parts.Regular, DashTheme.FontBody, DescriptionHint.Resolve(), DescriptionLength);

        // each choice on its own line with what it means, a newcomer can't be expected to know the words
        Label(form, "AccessLabel", LabelAccess);
        _accessSlot = form.AddSlot("Access");
        _accessSlot.AttachComponent<RectTransform>();
        var accessColumn = _accessSlot.AttachComponent<VerticalLayout>();
        accessColumn.Spacing.Value = 4f;
        accessColumn.StretchWidth.Value = true;
        accessColumn.StretchHeight.Value = false;
        foreach (var level in AccessLabels.Offered(hostedForGroup: false))
        {
            var captured = level;
            var line = _accessSlot.AddSlot(level.ToString());
            line.AttachComponent<RectTransform>();
            BrowserParts.Height(line, AccessRowHeight);
            var lineRow = line.AttachComponent<HorizontalLayout>();
            lineRow.Spacing.Value = DashTheme.Gap;
            lineRow.StretchWidth.Value = false;
            lineRow.StretchHeight.Value = true;
            string label = AccessLabels.Label(level).Resolve();
            var pill = parts.AddButton(line, label, 132f, AccessRowHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
                DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickAccess(captured));
            var hintSlot = line.AddSlot("Hint");
            hintSlot.AttachComponent<RectTransform>();
            BrowserParts.Flex(hintSlot, 1f, 1f);
            var hint = parts.Label(hintSlot, AccessLabels.Hint(level, false).Resolve(), DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);
            _access.Add((level, pill, hint));
        }
        BrowserParts.Height(_accessSlot, _access.Count * AccessRowHeight + System.Math.Max(0, _access.Count - 1) * 4f);

        Label(form, "LanguageLabel", LabelLanguage);
        var languages = Wrap(form, "Languages");
        AddLanguage(languages, string.Empty, NotSaid.Resolve());
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string own = SessionLanguages.FromSystem() ?? string.Empty;
        if (own.Length > 0 && seen.Add(own))
            AddLanguage(languages, own, WorldBrowsingWords.Language(own));
        foreach (var code in FirstLanguages)
        {
            if (seen.Add(code))
                AddLanguage(languages, code, WorldBrowsingWords.Language(code));
        }
        foreach (var code in SessionLanguages.All)
        {
            if (seen.Add(code))
                AddLanguage(languages, code, WorldBrowsingWords.Language(code), extra: true);
        }
        _moreLanguages = parts.AddButton(languages, MoreLanguages.Resolve(), PillWidth(MoreLanguages.Resolve()), DashTheme.ControlHeight,
            DashTheme.Field, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, ToggleLanguages);

        Label(form, "CategoryLabel", LabelCategory);
        var categories = Wrap(form, "Categories");
        AddCategory(categories, string.Empty, NotSaid.Resolve());
        foreach (var id in SessionCategories.All)
            AddCategory(categories, id, WorldBrowsingWords.Category(id));

        Label(form, "MoodLabel", LabelMood);
        var moods = Wrap(form, "Moods");
        foreach (var id in SessionMoods.All)
        {
            string captured = id;
            string word = WorldBrowsingWords.Mood(id);
            var pill = parts.AddButton(moods, word, PillWidth(word), DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => ToggleMood(captured));
            _moods.Add((id, pill));
        }

        Label(form, "RegionLabel", LabelRegion);
        _regionRow = Wrap(form, "Regions");
        var noteSlot = form.AddSlot("RegionNote");
        noteSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(noteSlot, LabelHeight);
        _regionNote = parts.Label(noteSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        Label(form, "MaxLabel", LabelMax);
        var maxRow = form.AddSlot("MaxUsers");
        maxRow.AttachComponent<RectTransform>();
        BrowserParts.Height(maxRow, DashTheme.ControlHeight);
        var maxLayout = maxRow.AttachComponent<HorizontalLayout>();
        maxLayout.Spacing.Value = DashTheme.Gap;
        maxLayout.StretchWidth.Value = false;
        maxLayout.StretchHeight.Value = true;
        var sliderBuilder = new UIBuilder(maxRow);
        sliderBuilder.Font(parts.Regular)
            .TextColor(DashTheme.Text)
            .ForegroundColor(DashTheme.Accent)
            .BackgroundColor(DashTheme.Field)
            .FontSize(DashTheme.FontBody)
            .MinWidth(200f)
            .PreferredWidth(420f)
            .FlexibleWidth(1f);
        Text? valueLabel = null;
        _slider = sliderBuilder.Slider(MaxUsers, MinUsers, MostUsers, (_, value) =>
        {
            MaxUsers = (int)MathF.Round(value);
            BrowserParts.SetText(valueLabel, MaxUsers.ToString());
        });
        var sliderSize = BrowserParts.Height(_slider.Slot, DashTheme.ControlHeight);
        sliderSize.MinWidth.Value = 120f;
        sliderSize.PreferredWidth.Value = 420f;
        sliderSize.FlexibleWidth.Value = 1f;
        var valueSlot = maxRow.AddSlot("Value");
        valueSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(valueSlot, 56f, DashTheme.ControlHeight);
        valueLabel = parts.Label(valueSlot, MaxUsers.ToString(), DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold, TextHorizontalAlignment.Right);
        _maxValue = valueLabel;

        _mature = new MatureSwitchRow(parts, form, dirty);

        var resetRow = form.AddSlot("Reset");
        resetRow.AttachComponent<RectTransform>();
        BrowserParts.Height(resetRow, DashTheme.ControlHeight);
        var resetLayout = resetRow.AttachComponent<HorizontalLayout>();
        resetLayout.StretchWidth.Value = false;
        resetLayout.StretchHeight.Value = true;
        var reset = parts.AddButton(resetRow, ResetLabel.Resolve(), 132f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, ResetChoices);
        LocaleTextRegistry.Bind(reset.Text, ResetLabel);
        TakeKept();
        Paint();
    }

    private void TakeKept()
    {
        Access = Kept.Access ?? EngineSettings.DefaultJoinLevel;
        Language = Kept.Language;
        Category = Kept.Category;
        Moods.Clear();
        Moods.AddRange(Kept.Moods);
        Region = Kept.Region;
        MaxUsers = Kept.MaxUsers;
        _slider.Value.Value = MaxUsers;
        BrowserParts.SetText(_maxValue, MaxUsers.ToString());
    }

    public IReadOnlyList<(World.WorldAccessLevel Level, PillButton Pill, Text Hint)> AccessChoices => _access;

    public void ShowAccess(bool show) => BrowserParts.SetActive(_accessSlot, show);

    // a fresh sheet starts from what the last one ended on
    public void Open(string? description = null)
    {
        TakeKept();
        _description.Text.Value = description ?? string.Empty;
        _mature.Set(false, false);
        WorldDirectory.MeasureRegions();
        _regionKey = RegionsUnread;
        Paint();
    }

    public void Remember()
    {
        Kept.Access = Access;
        Kept.Language = Language;
        Kept.Category = Category;
        Kept.Moods = new List<string>(Moods);
        Kept.Region = Region;
        Kept.MaxUsers = MaxUsers;
    }

    public SessionListing Listing(string? name) => new()
    {
        Name = name,
        Description = Description,
        Language = Language,
        Category = Category,
        Moods = new List<string>(Moods),
    };

    public void PickAccess(World.WorldAccessLevel level)
    {
        Access = level;
        Paint();
    }

    public void PickLanguage(string code)
    {
        Language = code;
        Paint();
    }

    public void PickCategory(string id)
    {
        Category = id;
        Paint();
    }

    public void ToggleMood(string id)
    {
        if (!Moods.Remove(id))
        {
            if (Moods.Count >= SessionMoods.Max)
                Moods.RemoveAt(0);
            Moods.Add(id);
        }
        Paint();
    }

    public void PickRegion(string? region)
    {
        Region = region;
        Paint();
    }

    private void ResetChoices()
    {
        Access = EngineSettings.DefaultJoinLevel;
        Language = SessionLanguages.FromSystem() ?? string.Empty;
        Category = string.Empty;
        Moods.Clear();
        Region = null;
        MaxUsers = DefaultUsers;
        _slider.Value.Value = MaxUsers;
        BrowserParts.SetText(_maxValue, MaxUsers.ToString());
        Paint();
    }

    private void ToggleLanguages()
    {
        _allLanguages = !_allLanguages;
        Paint();
    }

    // region pills follow the measured relays, rebuilt only when the list or a round trip moves
    public void Tick()
    {
        var regions = WorldDirectory.Regions();
        var key = new System.Text.StringBuilder();
        foreach (var region in regions)
            key.Append(region.Region).Append('=').Append(region.PingMs?.ToString() ?? "?").Append(region.HasRoom ? '+' : '-').Append(';');
        string signature = key.ToString();
        if (signature == _regionKey)
            return;
        _regionKey = signature;
        foreach (var (_, pill) in _regions)
            pill.Root.Destroy();
        _regions.Clear();
        if (regions.Count == 0)
        {
            BrowserParts.SetText(_regionNote, RegionNone.Resolve());
            _dirty();
            return;
        }
        var nearest = WorldDirectory.NearestRegion();
        string autoLabel = RegionAuto(nearest != null ? WorldBrowsingWords.Region(nearest.Region) : string.Empty,
            PingWord(nearest?.PingMs)).Resolve().Trim();
        AddRegion(null, autoLabel);
        foreach (var region in regions)
            AddRegion(region.Region, RegionPick(WorldBrowsingWords.Region(region.Region), PingWord(region.PingMs)).Resolve().Trim());
        BrowserParts.SetText(_regionNote, string.Empty);
        Paint();
    }

    private static string PingWord(int? ms) => ms is { } value ? Ms(value).Resolve() : RegionMeasuring.Resolve();

    private void AddRegion(string? region, string label)
    {
        string? captured = region;
        var pill = _parts.AddButton(_regionRow, label, PillWidth(label), DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickRegion(captured));
        _regions.Add((region, pill));
    }

    private void AddLanguage(Slot row, string code, string word, bool extra = false)
    {
        string captured = code;
        var pill = _parts.AddButton(row, word, PillWidth(word), DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickLanguage(captured));
        _languages.Add((code, pill));
        if (extra)
            _extraLanguages.Add(pill);
    }

    private void AddCategory(Slot row, string id, string word)
    {
        string captured = id;
        var pill = _parts.AddButton(row, word, PillWidth(word), DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickCategory(captured));
        _categories.Add((id, pill));
    }

    private void Paint()
    {
        foreach (var (level, pill, hint) in _access)
        {
            ActionPaint.Pick(pill, level == Access);
            BrowserParts.SetColor(hint.Color, level == Access ? DashTheme.Text : DashTheme.TextMuted);
        }
        foreach (var (code, pill) in _languages)
        {
            ActionPaint.Pick(pill, code == Language);
            // a picked language from the long list stays in sight with the list folded
            bool extra = _extraLanguages.Contains(pill);
            pill.SetActive(!extra || _allLanguages || code == Language);
        }
        _moreLanguages.SetLabel((_allLanguages ? FewerLanguages : MoreLanguages).Resolve());
        foreach (var (id, pill) in _categories)
            ActionPaint.Pick(pill, id == Category);
        foreach (var (id, pill) in _moods)
            ActionPaint.Pick(pill, Moods.Contains(id));
        foreach (var (region, pill) in _regions)
            ActionPaint.Pick(pill, region == Region);
        _dirty();
    }

    private void Label(Slot parent, string name, LocaleText text)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, LabelHeight);
        LocaleTextRegistry.Bind(_parts.Label(slot, text.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), text);
    }

    private static Slot Wrap(Slot parent, string name)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var wrap = slot.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = PillGap;
        wrap.LineSpacing.Value = PillGap;
        wrap.RowAlignment.Value = LayoutAlignment.Start;
        return slot;
    }

    // Lato at FontSmall semibold is about 6.4 units a character plus pill padding
    internal static float PillWidth(string label) => MathF.Max(64f, label.Length * 6.4f + 28f);
}
