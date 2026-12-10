// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.WorldBrowsing;

// words for the browsing vocabulary, so both browsers say the same thing -xlinka
public static class WorldBrowsingWords
{
    private static readonly LocaleText CategoryHangout = "WorldData.Category.Hangout".AsLocale("Hanging out");
    private static readonly LocaleText CategoryGames = "WorldData.Category.Games".AsLocale("Games");
    private static readonly LocaleText CategoryMusic = "WorldData.Category.Music".AsLocale("Music");
    private static readonly LocaleText CategoryArt = "WorldData.Category.Art".AsLocale("Art");
    private static readonly LocaleText CategoryBuilding = "WorldData.Category.Building".AsLocale("Building");
    private static readonly LocaleText CategoryLearning = "WorldData.Category.Learning".AsLocale("Learning");
    private static readonly LocaleText CategoryExploring = "WorldData.Category.Exploring".AsLocale("Exploring");
    private static readonly LocaleText CategoryRoleplay = "WorldData.Category.Roleplay".AsLocale("Roleplay");
    private static readonly LocaleText CategoryAvatars = "WorldData.Category.Avatars".AsLocale("Avatars");
    private static readonly LocaleText CategoryEvents = "WorldData.Category.Events".AsLocale("Events");
    private static readonly LocaleText CategoryNone = "WorldData.Category.None".AsLocale("Other");

    private static readonly LocaleText MoodCalm = "WorldData.Mood.Calm".AsLocale("Calm");
    private static readonly LocaleText MoodLively = "WorldData.Mood.Lively".AsLocale("Lively");
    private static readonly LocaleText MoodChatty = "WorldData.Mood.Chatty".AsLocale("Chatty");
    private static readonly LocaleText MoodQuiet = "WorldData.Mood.Quiet".AsLocale("Quiet");
    private static readonly LocaleText MoodNewcomers = "WorldData.Mood.Newcomers".AsLocale("New faces welcome");
    private static readonly LocaleText MoodCreative = "WorldData.Mood.Creative".AsLocale("Creative");
    private static readonly LocaleText MoodCompetitive = "WorldData.Mood.Competitive".AsLocale("Competitive");
    private static readonly LocaleText MoodCosy = "WorldData.Mood.Cosy".AsLocale("Cosy");
    private static readonly LocaleText MoodSilly = "WorldData.Mood.Silly".AsLocale("Silly");
    private static readonly LocaleText MoodFocused = "WorldData.Mood.Focused".AsLocale("Focused");

    private static readonly LocaleText LabelFlashing = "WorldData.Label.Flashing".AsLocale("Flashing lights");
    private static readonly LocaleText LabelLoud = "WorldData.Label.Loud".AsLocale("Sudden loud sounds");
    private static readonly LocaleText LabelScary = "WorldData.Label.Scary".AsLocale("Scary");
    private static readonly LocaleText LabelViolence = "WorldData.Label.Violence".AsLocale("Violence");
    private static readonly LocaleText LabelMotion = "WorldData.Label.Motion".AsLocale("Intense motion");
    private static readonly LocaleText LabelLanguage = "WorldData.Label.Language".AsLocale("Strong language");

    private static readonly LocaleText LabelHintFlashing = "WorldData.LabelHint.Flashing".AsLocale("Strobes or fast flashes that can affect people sensitive to light.");
    private static readonly LocaleText LabelHintLoud = "WorldData.LabelHint.Loud".AsLocale("Noises that suddenly get very loud.");
    private static readonly LocaleText LabelHintScary = "WorldData.LabelHint.Scary".AsLocale("Frights, jump scares or a horror mood.");
    private static readonly LocaleText LabelHintViolence = "WorldData.LabelHint.Violence".AsLocale("Fighting, weapons or people getting hurt.");
    private static readonly LocaleText LabelHintMotion = "WorldData.LabelHint.Motion".AsLocale("Fast or forced movement that can make people feel sick.");
    private static readonly LocaleText LabelHintLanguage = "WorldData.LabelHint.Language".AsLocale("Swearing or crude words.");

    private static readonly LocaleText PlatformStandalone = "WorldData.Platform.Standalone".AsLocale("Works on standalone");
    private static readonly LocaleText PlatformPc = "WorldData.Platform.Pc".AsLocale("PC only");
    private static readonly LocaleText PlatformUnknown = "WorldData.Platform.Unknown".AsLocale("Device not said");

    private static readonly LocaleText BlockAlreadyHere = "WorldData.Block.AlreadyHere".AsLocale("You're already in this session.");
    private static readonly LocaleText BlockFull = "WorldData.Block.Full".AsLocale("This session is full.");
    private static readonly LocaleText BlockDifferentVersion = "WorldData.Block.DifferentVersion".AsLocale("This session runs a different version of the game.");
    private static readonly LocaleText BlockNeedsAge = "WorldData.Block.NeedsAge".AsLocale("This session is for accounts with a verified age.");
    private static readonly LocaleText BlockNoAddress = "WorldData.Block.NoAddress".AsLocale("This session can't be reached.");

    private static readonly LocaleText RegionEu = "WorldData.Region.Eu".AsLocale("Europe");
    private static readonly LocaleText RegionUs = "WorldData.Region.Us".AsLocale("North America");
    private static readonly LocaleText RegionUsEast = "WorldData.Region.Useast".AsLocale("US East");
    private static readonly LocaleText RegionUsWest = "WorldData.Region.Uswest".AsLocale("US West");
    private static readonly LocaleText RegionAsia = "WorldData.Region.Asia".AsLocale("Asia");
    private static readonly LocaleText RegionOceania = "WorldData.Region.Oceania".AsLocale("Oceania");
    private static readonly LocaleText RegionSa = "WorldData.Region.Sa".AsLocale("South America");
    private static readonly LocaleText RegionLocal = "WorldData.Region.Local".AsLocale("This network");

    private static readonly LocaleText Unmeasured = "WorldData.Ping.Unmeasured".AsLocale("not measured");
    private static readonly LocaleText AnyLanguage = "WorldData.Language.None".AsLocale("Any language");

    public static string Category(string? id) => id switch
    {
        "hangout" => CategoryHangout.Resolve(),
        "games" => CategoryGames.Resolve(),
        "music" => CategoryMusic.Resolve(),
        "art" => CategoryArt.Resolve(),
        "building" => CategoryBuilding.Resolve(),
        "learning" => CategoryLearning.Resolve(),
        "exploring" => CategoryExploring.Resolve(),
        "roleplay" => CategoryRoleplay.Resolve(),
        "avatars" => CategoryAvatars.Resolve(),
        "events" => CategoryEvents.Resolve(),
        _ => CategoryNone.Resolve(),
    };

    public static string Mood(string? id) => id switch
    {
        "calm" => MoodCalm.Resolve(),
        "lively" => MoodLively.Resolve(),
        "chatty" => MoodChatty.Resolve(),
        "quiet" => MoodQuiet.Resolve(),
        "newcomers" => MoodNewcomers.Resolve(),
        "creative" => MoodCreative.Resolve(),
        "competitive" => MoodCompetitive.Resolve(),
        "cosy" => MoodCosy.Resolve(),
        "silly" => MoodSilly.Resolve(),
        "focused" => MoodFocused.Resolve(),
        _ => string.Empty,
    };

    // the language's own name, whatever language the game is in
    public static string Language(string? code) => string.IsNullOrEmpty(code) ? AnyLanguage.Resolve() : SessionLanguages.NameOf(code);

    public static string Label(string? id) => id switch
    {
        "flashing" => LabelFlashing.Resolve(),
        "loud" => LabelLoud.Resolve(),
        "scary" => LabelScary.Resolve(),
        "violence" => LabelViolence.Resolve(),
        "motion" => LabelMotion.Resolve(),
        "language" => LabelLanguage.Resolve(),
        _ => id ?? string.Empty,
    };

    public static string LabelHint(string? id) => id switch
    {
        "flashing" => LabelHintFlashing.Resolve(),
        "loud" => LabelHintLoud.Resolve(),
        "scary" => LabelHintScary.Resolve(),
        "violence" => LabelHintViolence.Resolve(),
        "motion" => LabelHintMotion.Resolve(),
        "language" => LabelHintLanguage.Resolve(),
        _ => string.Empty,
    };

    public static string Platform(string? id) => id switch
    {
        "standalone" => PlatformStandalone.Resolve(),
        "pc" => PlatformPc.Resolve(),
        _ => PlatformUnknown.Resolve(),
    };

    // a region the list knows by name, else its code as the node gives it
    public static string Region(string? region) => region?.Trim().ToLowerInvariant() switch
    {
        "eu" => RegionEu.Resolve(),
        "us" => RegionUs.Resolve(),
        "us-east" => RegionUsEast.Resolve(),
        "us-west" => RegionUsWest.Resolve(),
        "asia" => RegionAsia.Resolve(),
        "oceania" => RegionOceania.Resolve(),
        "sa" => RegionSa.Resolve(),
        "local" => RegionLocal.Resolve(),
        _ => (region ?? string.Empty).ToUpperInvariant(),
    };

    public static string Block(JoinBlock block) => block switch
    {
        JoinBlock.AlreadyHere => BlockAlreadyHere.Resolve(),
        JoinBlock.Full => BlockFull.Resolve(),
        JoinBlock.DifferentVersion => BlockDifferentVersion.Resolve(),
        JoinBlock.NeedsAge => BlockNeedsAge.Resolve(),
        JoinBlock.NoAddress => BlockNoAddress.Resolve(),
        _ => string.Empty,
    };

    public static string Ping(int? ms) => ms is { } value ? "WorldData.Ping".AsLocale("{0} ms", value).Resolve() : Unmeasured.Resolve();
}
