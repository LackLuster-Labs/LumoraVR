// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

// choices carry over to the next session started in this run, Reset puts the defaults back - xlinka
internal sealed class SessionOptionsForm
{
    private const int MinUsers = 1;
    private const int MostUsers = 64;
    private const int DefaultUsers = 16;
    private const int DescriptionLength = 512;

    private static readonly LocaleText SectionPeople = "Worlds.Sheet.Section.People".AsLocale("People");
    private static readonly LocaleText SectionListing = "Worlds.Sheet.Section.Listing".AsLocale("What others read about it");
    private static readonly LocaleText SectionPlace = "Worlds.Sheet.Region".AsLocale("Where it runs");
    private static readonly LocaleText LabelAccess = "Worlds.HostAs.Access".AsLocale("Who can join");
    private static readonly LocaleText LabelDescription = "Worlds.Sheet.Description".AsLocale("About this session");
    private static readonly LocaleText DescriptionHint = "Worlds.Sheet.Description.Hint".AsLocale("A line people read before joining (optional)");
    private static readonly LocaleText LabelLanguage = "Worlds.Sheet.Language".AsLocale("Language spoken");
    private static readonly LocaleText LabelCategory = "Worlds.Sheet.Category".AsLocale("What it's for");
    private static readonly LocaleText LabelMood = "Worlds.Sheet.Mood".AsLocale("Mood, up to 3");
    private static readonly LocaleText LabelRegion = "Worlds.Sheet.Region.Label".AsLocale("Region");
    private static readonly LocaleText LabelMax = "Worlds.HostAs.Max".AsLocale("Max users");
    private static readonly LocaleText NotSaid = "Worlds.Sheet.NotSaid".AsLocale("Not set");
    private static readonly LocaleText RegionMeasuring = "Worlds.Sheet.Region.Measuring".AsLocale("Measuring…");
    private static readonly LocaleText RegionNone = "Worlds.Sheet.Region.None".AsLocale("No relay listed yet, the session runs from your own connection");
    private static readonly LocaleText ResetLabel = "Worlds.Sheet.Reset".AsLocale("Reset choices");
    private static readonly LocaleText ResetHint = "Worlds.Sheet.Reset.Hint".AsLocale("Puts who can join and everything under it back to your defaults");
    private static readonly LocaleText ResetWord = "Worlds.Sheet.Reset.Button".AsLocale("Reset");
    private static readonly LocaleText MatureLabel = "Worlds.Host.Mature".AsLocale("18+");
    private static readonly LocaleText MatureHint = "Worlds.Host.Mature.Hint".AsLocale("Off the lists for anyone without a verified age, and only accounts with one can join");
    private static readonly LocaleText MatureForced = "Worlds.Host.Mature.Forced".AsLocale("Its owner marked this world mature, so it stays 18+");

    private static LocaleText RegionAuto(string region, string ping) => "Worlds.Sheet.Region.Auto".AsLocale("Nearest · {0} {1}", region, ping);
    private static LocaleText RegionPick(string region, string ping) => "Worlds.Sheet.Region.Pick".AsLocale("{0} {1}", region, ping);
    private static LocaleText Ms(int ms) => "Worlds.Sheet.Ms".AsLocale("{0} ms", ms);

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

    private readonly Action _redraw;
    private readonly List<World.WorldAccessLevel> _levels = new(AccessLabels.Offered(hostedForGroup: false));
    private readonly List<string> _languages = new();
    private readonly List<string> _categories = new() { string.Empty };
    private readonly List<string?> _regions = new();
    // never equal to a real region key, so the first check always fills the list
    private const string RegionsUnread = "(unread)";
    private string _regionKey = RegionsUnread;
    private ListingDropdown? _accessRow;
    private ListingDropdown? _regionRow;
    private ListingToggle? _matureRow;
    private bool _mature;
    private bool _matureLocked;
    private string _description = string.Empty;

    public World.WorldAccessLevel Access { get; private set; } = EngineSettings.DefaultJoinLevel;
    public string Language { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public readonly List<string> Moods = new();
    // null = the nearest region
    public string? Region { get; private set; }
    public int MaxUsers { get; private set; } = DefaultUsers;
    public bool Mature => _mature && !_matureLocked;
    public string Description => _description.Trim();

    // redraw runs when a row's words or the rows themselves changed
    public SessionOptionsForm(Action redraw)
    {
        _redraw = redraw;
        // empty = no language given, then the system's own, then the rest
        _languages.Add(string.Empty);
        string own = SessionLanguages.FromSystem() ?? string.Empty;
        if (own.Length > 0)
            _languages.Add(own);
        foreach (var code in SessionLanguages.All)
        {
            if (!_languages.Contains(code))
                _languages.Add(code);
        }
        _categories.AddRange(SessionCategories.All);
        TakeKept();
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
    }

    // a fresh sheet starts from what the last one ended on
    public void Open(string? description = null)
    {
        TakeKept();
        _description = description ?? string.Empty;
        _mature = _matureLocked = false;
        WorldDirectory.MeasureRegions();
        _regionKey = RegionsUnread;
    }

    // the owner marked the world mature, the host cant take that off
    public void LockMature()
    {
        _mature = _matureLocked = true;
        _redraw();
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

    // access = false for a group session, the group decides who gets in so the access row is left out
    public void AddRows(ListingItemSource rows, bool access)
    {
        rows.AddRoot(new ListingHeader("h.people", SectionPeople));
        _accessRow = null;
        if (access)
        {
            var labels = new string[_levels.Count];
            var hints = new string[_levels.Count];
            for (int i = 0; i < _levels.Count; i++)
                (labels[i], hints[i]) = (AccessLabels.Label(_levels[i]).Resolve(), AccessLabels.Hint(_levels[i], false).Resolve());
            _accessRow = rows.AddRoot(new ListingDropdown("access", LabelAccess)
            {
                Options = labels,
                OptionDetails = hints,
                Read = () => _levels.IndexOf(Access),
                Write = index => Pick(() => Access = _levels[index]),
            });
        }
        rows.AddRoot(new ListingSlider("max", LabelMax)
        {
            Min = MinUsers,
            Max = MostUsers,
            Step = 1f,
            Read = () => MaxUsers,
            Write = value => MaxUsers = (int)MathF.Round(value),
            Format = value => ((int)value).ToString(),
        });
        _matureRow = rows.AddRoot(new ListingToggle("mature", MatureLabel) { Read = () => _mature || _matureLocked, Write = value => _mature = value });

        rows.AddRoot(new ListingHeader("h.listing", SectionListing));
        rows.AddRoot(new SheetArea("about", LabelDescription)
        {
            Read = () => _description,
            Write = text => _description = text ?? string.Empty,
            Placeholder = DescriptionHint,
            MaxLength = DescriptionLength,
            Tall = 54f,
        });
        rows.AddRoot(new ListingDropdown("language", LabelLanguage)
        {
            Options = _languages.ConvertAll(code => code.Length == 0 ? NotSaid.Resolve() : WorldBrowsingWords.Language(code)),
            Read = () => _languages.IndexOf(Language),
            Write = index => Pick(() => Language = _languages[index]),
        });
        rows.AddRoot(new ListingDropdown("category", LabelCategory)
        {
            Options = _categories.ConvertAll(id => id.Length == 0 ? NotSaid.Resolve() : WorldBrowsingWords.Category(id)),
            Read = () => _categories.IndexOf(Category),
            Write = index => Pick(() => Category = _categories[index]),
        });
        var moods = new List<(string, string, string)>();
        foreach (var id in SessionMoods.All)
            moods.Add((id, WorldBrowsingWords.Mood(id), string.Empty));
        rows.AddRoot(new SheetPicks("moods", LabelMood) { Options = moods, Picked = Moods.Contains, Press = ToggleMood });

        rows.AddRoot(new ListingHeader("h.place", SectionPlace));
        _regionRow = rows.AddRoot(new ListingDropdown("region", LabelRegion)
        {
            Options = Array.Empty<string>(),
            Read = () => _regions.IndexOf(Region),
            Write = index => Pick(() => Region = _regions[index]),
        });
        rows.AddRoot(new ListingAction("reset", ResetLabel) { DetailText = ResetHint, ButtonLabel = ResetWord, Invoke = ResetChoices });
        ReadRegions();
        Tell();
    }

    private void Pick(Action write)
    {
        write();
        Tell();
        _redraw();
    }

    public void PickAccess(World.WorldAccessLevel level) => Pick(() => Access = level);

    public void PickRegion(string? region) => Pick(() => Region = region);

    public void ToggleMood(string id)
    {
        if (!Moods.Remove(id))
        {
            if (Moods.Count >= SessionMoods.Max)
                Moods.RemoveAt(0);
            Moods.Add(id);
        }
        _redraw();
    }

    private void ResetChoices() => Pick(() =>
    {
        Access = EngineSettings.DefaultJoinLevel;
        Language = SessionLanguages.FromSystem() ?? string.Empty;
        Category = string.Empty;
        Moods.Clear();
        Region = null;
        MaxUsers = DefaultUsers;
    });

    private void Tell()
    {
        if (_accessRow != null)
            _accessRow.DetailText = AccessLabels.Hint(Access, false);
        if (_matureRow != null)
        {
            _matureRow.DetailText = _matureLocked ? MatureForced : MatureHint;
            _matureRow.Interactable = !_matureLocked;
        }
    }

    public void Tick()
    {
        if (_regionRow == null || !RegionsMoved())
            return;
        ReadRegions();
        _redraw();
    }

    private bool RegionsMoved()
    {
        var key = new System.Text.StringBuilder();
        foreach (var region in WorldDirectory.Regions())
            key.Append(region.Region).Append('=').Append(region.PingMs?.ToString() ?? "?").Append(region.HasRoom ? '+' : '-').Append(';');
        if (key.ToString() == _regionKey)
            return false;
        _regionKey = key.ToString();
        return true;
    }

    private void ReadRegions()
    {
        if (_regionRow == null)
            return;
        var regions = WorldDirectory.Regions();
        var nearest = WorldDirectory.NearestRegion();
        var words = new List<string> { RegionAuto(nearest != null ? WorldBrowsingWords.Region(nearest.Region) : string.Empty, PingWord(nearest?.PingMs)).Resolve().Trim() };
        _regions.Clear();
        _regions.Add(null);
        foreach (var region in regions)
        {
            _regions.Add(region.Region);
            words.Add(RegionPick(WorldBrowsingWords.Region(region.Region), PingWord(region.PingMs)).Resolve().Trim());
        }
        _regionRow.Options = regions.Count == 0 ? new List<string> { NotSaid.Resolve() } : words;
        _regionRow.Interactable = regions.Count > 0;
        _regionRow.DetailText = regions.Count == 0 ? RegionNone : LocaleText.Empty;
    }

    private static string PingWord(int? ms) => ms is { } value ? Ms(value).Resolve() : RegionMeasuring.Resolve();
}
