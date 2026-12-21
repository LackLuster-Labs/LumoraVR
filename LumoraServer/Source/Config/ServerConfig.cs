// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Lumora.Nexus.Cloud;
using Lumora.Server.Logging;
using Lumora.Warden;

namespace Lumora.Server.Config;

// config.json is operator data only: worlds, people by account id, switches. never the key, bans and world state stay
// where the game keeps them - xlinka
public sealed record ServerConfig
{
    public const string KeyEnvironment = "LUMORA_HOST_KEY";
    public const string KeyPrefix = "lmh_";
    public const int MaxWorlds = 32;
    public const int MaxPeople = 1024;
    // the session id allocator's ceiling - xlinka
    public const int MaxUsersCap = 253;

    public string SourcePath { get; init; } = string.Empty;
    public string BaseFolder { get; init; } = string.Empty;
    public ServerSection Server { get; init; } = new();
    public FeatureSwitches Features { get; init; } = FeatureSwitches.AllOn;
    public IReadOnlyDictionary<string, string> Roles { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<string> Bans { get; init; } = new List<string>();
    public IReadOnlyList<WorldEntry> Worlds { get; init; } = new List<WorldEntry>();

    public static ConfigLoad Load(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            return Failed($"'{path}' is not a usable path ({ex.Message})");
        }
        if (!File.Exists(full))
            return Failed($"no config at {full}");
        string text;
        try
        {
            text = File.ReadAllText(full);
        }
        catch (Exception ex)
        {
            return Failed($"couldn't read {full} ({ex.Message})");
        }
        return Parse(text, Path.GetDirectoryName(full) ?? Directory.GetCurrentDirectory(), full);
    }

    private static ConfigLoad Failed(string message) => new(null, new[] { new ConfigProblem(string.Empty, message) });

    public static ConfigLoad Parse(string json, string baseFolder, string sourcePath = "config.json")
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 32,
            });
        }
        catch (JsonException ex)
        {
            long line = (ex.LineNumber ?? 0) + 1, column = (ex.BytePositionInLine ?? 0) + 1;
            return Failed($"{Path.GetFileName(sourcePath)} isn't valid JSON at line {line}, column {column}: {Tidy(ex.Message)}");
        }

        using (document)
        {
            var reader = new ConfigReader();
            var root = document.RootElement;
            FindKeys(reader, root, string.Empty);
            if (!reader.Object(root, string.Empty, "$schema", "server", "features", "roles", "bans", "worlds"))
                return new ConfigLoad(null, reader.Problems);

            var server = ReadServer(reader, root, baseFolder);
            var features = ReadFeatures(reader, root);
            var roles = ReadPeopleRoles(reader, root, "roles");
            var bans = ReadAccounts(reader, root, string.Empty, "bans");
            var worlds = ReadWorlds(reader, root, baseFolder);

            if (!features.WebAccess && server.WebHosts.Count > 0)
                reader.Warn("server.webHosts", "ignored while features.webAccess is false, nothing reaches the web");
            if (!features.FileImport)
                reader.Warn("features.fileImport", "there is no world switch for imports yet, false doesn't stop anyone importing");

            var config = new ServerConfig
            {
                SourcePath = sourcePath,
                BaseFolder = baseFolder,
                Server = server,
                Features = features,
                Roles = roles,
                Bans = bans,
                Worlds = worlds,
            };
            bool failed = reader.Problems.Exists(p => !p.Warning);
            return new ConfigLoad(failed ? null : config, reader.Problems);
        }
    }

    private static string Tidy(string message)
    {
        int cut = message.IndexOf(" Path:", StringComparison.Ordinal);
        return cut > 0 ? message.Substring(0, cut) : message;
    }

    // anything that looks like a host key anywhere in the file is refused, not just in a field meant for it - xlinka
    private static void FindKeys(ConfigReader reader, JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    FindKeys(reader, property.Value, ConfigReader.Join(path, property.Name));
                break;
            case JsonValueKind.Array:
                int i = 0;
                foreach (var item in element.EnumerateArray())
                    FindKeys(reader, item, ConfigReader.Index(path, i++));
                break;
            case JsonValueKind.String:
                if (element.GetString() is { } text && text.TrimStart().StartsWith(KeyPrefix, StringComparison.Ordinal))
                    reader.Error(path, $"looks like a host key. a key never goes in config.json: put it in the file server.keyFile names, or in {KeyEnvironment}, and get a new one if this file was shared");
                break;
        }
    }

    private static ServerSection ReadServer(ConfigReader reader, JsonElement root, string baseFolder)
    {
        var section = new ServerSection { DataFolder = Folder(baseFolder, "data") };
        if (!ConfigReader.Has(root, "server", out var server))
            return section;
        const string at = "server";
        if (!reader.Object(server, at, "name", "keyFile", "tickRate", "dataFolder", "cacheFolder", "logFolder", "writeLogFiles",
                "console", "preferredRelay", "webHosts", "steam"))
            return section;

        string name = reader.String(server, at, "name", section.Name, 64)!.Trim();
        if (name.Length == 0)
        {
            reader.Error("server.name", "can't be empty");
            name = section.Name;
        }

        string? keyFile = reader.String(server, at, "keyFile", null, 1024);
        string? keyPath = string.IsNullOrWhiteSpace(keyFile) ? null : PathOf(reader, "server.keyFile", baseFolder, keyFile!);

        string relay = reader.String(server, at, "preferredRelay", "auto", 64)!.Trim();
        if (!string.Equals(relay, "auto", StringComparison.OrdinalIgnoreCase) && !WorldSource.IsPlainId(relay))
        {
            reader.Error("server.preferredRelay", "is \"auto\" or an official node id from the relay list, never an address");
            relay = "auto";
        }

        var hosts = new List<string>();
        var rawHosts = reader.Strings(server, at, "webHosts", 256, 253);
        for (int i = 0; i < rawHosts.Count; i++)
        {
            var host = HostPattern(rawHosts[i]);
            if (host == null)
                reader.Error($"server.webHosts[{i}]", $"'{rawHosts[i]}' is not a host name or a *.host.name pattern");
            else if (!hosts.Contains(host))
                hosts.Add(host);
        }

        return section with
        {
            Name = name,
            KeyFile = keyPath,
            TickRate = reader.Whole(server, at, "tickRate", section.TickRate, 10, 240),
            DataFolder = FolderSetting(reader, server, at, "dataFolder", baseFolder) ?? section.DataFolder,
            CacheFolder = FolderSetting(reader, server, at, "cacheFolder", baseFolder),
            LogFolder = FolderSetting(reader, server, at, "logFolder", baseFolder),
            WriteLogFiles = reader.Bool(server, at, "writeLogFiles", false),
            Console = ReadConsole(reader, server),
            PreferredRelay = string.Equals(relay, "auto", StringComparison.OrdinalIgnoreCase) ? "auto" : relay,
            WebHosts = hosts,
            Steam = reader.Bool(server, at, "steam", false),
        };
    }

    private static ConsoleSection ReadConsole(ConfigReader reader, JsonElement server)
    {
        if (!ConfigReader.Has(server, "console", out var console))
            return ConsoleSection.Default;
        const string at = "server.console";
        if (!reader.Object(console, at, "mode", "level", "colour", "levels"))
            return ConsoleSection.Default;
        string mode = reader.Choice(console, at, "mode", "auto", ("auto", "auto"), ("plain", "plain"), ("prompt", "prompt"));
        var level = Level(reader, console, at, "level", ServerLogLevel.Info);
        var levels = new Dictionary<string, ServerLogLevel>(StringComparer.OrdinalIgnoreCase);
        if (ConfigReader.Has(console, "levels", out var map))
        {
            if (map.ValueKind != JsonValueKind.Object)
                reader.Error(at + ".levels", $"should be an object of category: level, found {ConfigReader.Kind(map)}");
            else
            {
                foreach (var property in map.EnumerateObject())
                {
                    string path = at + ".levels." + property.Name;
                    if (!LogCategories.IsKnown(property.Name))
                        reader.Error(path, $"'{property.Name}' is not a log category, use one of {string.Join(", ", LogCategories.All)}");
                    else if (property.Value.ValueKind != JsonValueKind.String || !ServerLogLevels.TryParse(property.Value.GetString(), out var parsed))
                        reader.Error(path, $"should be one of {string.Join(", ", ServerLogLevels.Names)}");
                    else
                        levels[LogCategories.Canonical(property.Name)] = parsed;
                }
            }
        }
        return new ConsoleSection(mode, level, reader.Bool(console, at, "colour", true), levels);
    }

    private static ServerLogLevel Level(ConfigReader reader, JsonElement obj, string path, string name, ServerLogLevel fallback)
    {
        var text = reader.String(obj, path, name, null, 16);
        if (text == null)
            return fallback;
        if (ServerLogLevels.TryParse(text, out var level))
            return level;
        reader.Error(ConfigReader.Join(path, name), $"'{text}' is not one of {string.Join(", ", ServerLogLevels.Names)}");
        return fallback;
    }

    private static FeatureSwitches ReadFeatures(ConfigReader reader, JsonElement root)
    {
        if (!ConfigReader.Has(root, "features", out var features))
            return FeatureSwitches.AllOn;
        const string at = "features";
        if (!reader.Object(features, at, "voice", "scripts", "webAccess", "fileImport", "avatarChange", "spawnItems"))
            return FeatureSwitches.AllOn;
        return new FeatureSwitches(
            reader.Bool(features, at, "voice", true),
            reader.Bool(features, at, "scripts", true),
            reader.Bool(features, at, "webAccess", true),
            reader.Bool(features, at, "fileImport", true),
            reader.Bool(features, at, "avatarChange", true),
            reader.Bool(features, at, "spawnItems", true));
    }

    private static Dictionary<string, string> ReadPeopleRoles(ConfigReader reader, JsonElement obj, string name, string path = "")
    {
        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!ConfigReader.Has(obj, name, out var map))
            return roles;
        string at = ConfigReader.Join(path, name);
        if (map.ValueKind != JsonValueKind.Object)
        {
            reader.Error(at, $"should be an object of account id: role, found {ConfigReader.Kind(map)}");
            return roles;
        }
        foreach (var property in map.EnumerateObject())
        {
            string entry = at + "." + property.Name;
            if (!RoleNames.IsAccountId(property.Name))
            {
                reader.Error(entry, "people are named by account id (U-...), never by display name");
                continue;
            }
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                reader.Error(entry, $"should be a role in quotes, found {ConfigReader.Kind(property.Value)}");
                continue;
            }
            var role = RoleNames.Normalize(property.Value.GetString(), out var problem);
            if (role == null)
                reader.Error(entry, problem!);
            else
                roles[property.Name] = role;
        }
        if (roles.Count > MaxPeople)
            reader.Error(at, $"names {roles.Count} people, at most {MaxPeople}");
        return roles;
    }

    private static List<string> ReadAccounts(ConfigReader reader, JsonElement obj, string path, string name)
    {
        var accounts = new List<string>();
        var raw = reader.Strings(obj, path, name, MaxPeople, 128);
        string at = ConfigReader.Join(path, name);
        for (int i = 0; i < raw.Count; i++)
        {
            var id = raw[i].Trim();
            if (!RoleNames.IsAccountId(id))
                reader.Error(ConfigReader.Index(at, i), "people are named by account id (U-...), never by display name");
            else if (!accounts.Contains(id))
                accounts.Add(id);
        }
        return accounts;
    }

    private static List<WorldEntry> ReadWorlds(ConfigReader reader, JsonElement root, string baseFolder)
    {
        var worlds = new List<WorldEntry>();
        if (!ConfigReader.Has(root, "worlds", out var list))
        {
            reader.Error("worlds", "nothing to host, add at least one world");
            return worlds;
        }
        if (list.ValueKind != JsonValueKind.Array)
        {
            reader.Error("worlds", $"should be a list [ ... ], found {ConfigReader.Kind(list)}");
            return worlds;
        }
        int index = 0;
        foreach (var item in list.EnumerateArray())
        {
            var entry = ReadWorld(reader, item, ConfigReader.Index("worlds", index), index + 1, baseFolder);
            if (entry != null)
                worlds.Add(entry);
            index++;
        }
        if (index > MaxWorlds)
            reader.Error("worlds", $"holds {index} worlds, at most {MaxWorlds}");
        if (index == 0)
            reader.Error("worlds", "nothing to host, add at least one world");
        else if (worlds.Count == index && !worlds.Exists(w => w.Enabled))
            reader.Error("worlds", "every world is turned off, a server with nothing to host would just sit there");

        var ports = new Dictionary<ushort, int>();
        foreach (var world in worlds)
        {
            if (!world.Enabled || world.Port is not { } port)
                continue;
            if (ports.TryGetValue(port, out int first))
                reader.Error($"worlds[{world.Number - 1}].port", $"{port} is already worlds[{first - 1}]'s port");
            else
                ports[port] = world.Number;
        }
        return worlds;
    }

    private static WorldEntry? ReadWorld(ConfigReader reader, JsonElement item, string at, int number, string baseFolder)
    {
        if (!reader.Object(item, at, "enabled", "world", "name", "description", "tags", "access", "group", "maxUsers", "hidden",
                "mode", "mature", "defaultRole", "roles", "awayKickMinutes", "awayKickExempt", "autosaveMinutes", "saveOnStop",
                "saveTo", "restart", "invite", "port"))
            return null;

        WorldSource? source = null;
        if (!ConfigReader.Has(item, "world", out _))
            reader.Error(at + ".world", "needs a world, like \"preset:Grid\", \"published:<world id>\", \"item:<owner>/<folder>/<item>\", a lumora-inventory: share link or \"file:<path>\"");
        else
        {
            var text = reader.String(item, at, "world", null, 1024);
            if (text != null)
            {
                source = WorldSource.Parse(text, baseFolder, out var problem);
                if (source == null)
                    reader.Error(at + ".world", problem!);
                else if (source.Kind == WorldSourceKind.File && !File.Exists(source.Value))
                    reader.Warn(at + ".world", $"{source.Value} isn't there right now");
            }
        }

        string? name = reader.String(item, at, "name", null, 64)?.Trim();
        if (name != null && name.Length == 0)
            name = null;
        if (name != null && string.Equals(name, "LocalHome", StringComparison.OrdinalIgnoreCase))
        {
            reader.Error(at + ".name", "LocalHome is the name the game keeps for its own home");
            name = null;
        }

        var rawTags = reader.Strings(item, at, "tags", WorldTags.MaxTags, 64);
        var tags = new List<string>();
        for (int i = 0; i < rawTags.Count; i++)
        {
            if (WorldTags.IsSystem(rawTags[i]) || WorldTags.Normalize(rawTags[i]) is not { } tag)
                reader.Error($"{at}.tags[{i}]", $"'{rawTags[i]}' isn't a tag: up to {WorldTags.MaxLength} letters, digits, - _ + . and no ':'");
            else if (!tags.Contains(tag))
                tags.Add(tag);
        }

        var access = reader.Choice(item, at, "access", AccessChoice.Private,
            ("Public", AccessChoice.Public), ("Registered", AccessChoice.Registered), ("Friends", AccessChoice.Friends),
            ("FriendsOfFriends", AccessChoice.FriendsOfFriends), ("Group", AccessChoice.Group), ("GroupOpen", AccessChoice.GroupOpen),
            ("Private", AccessChoice.Private), ("LAN", AccessChoice.LAN));
        bool groupAccess = access is AccessChoice.Group or AccessChoice.GroupOpen;
        string? group = reader.String(item, at, "group", null, 128);
        // a world out of a group's inventory hosts for that group unless another is named - xlinka
        if (groupAccess && string.IsNullOrWhiteSpace(group) && source is { IsGroupItem: true })
            group = source.ItemOwner;
        if (groupAccess && string.IsNullOrWhiteSpace(group))
            reader.Error(at + ".group", $"access {access} needs the group's id (or a world from that group's inventory), and the key's owner has to be Builder or above in it");
        else if (groupAccess && !WorldSource.IsPlainId(group!.Trim()))
            reader.Error(at + ".group", "a group id is letters, digits, '-' and '_' only");
        else if (!groupAccess && !string.IsNullOrWhiteSpace(group))
            reader.Error(at + ".group", "only means something with access Group or GroupOpen");

        WorldMode? mode = null;
        if (ConfigReader.Has(item, "mode", out _))
            mode = reader.Choice<WorldMode?>(item, at, "mode", null, ("Builder", WorldMode.Builder), ("Social", WorldMode.Social), ("Event", WorldMode.Event));

        string? defaultRole = null;
        var defaultText = reader.String(item, at, "defaultRole", null, 64);
        if (defaultText != null)
        {
            defaultRole = RoleNames.Normalize(defaultText, out var problem);
            if (defaultRole == null)
                reader.Error(at + ".defaultRole", problem!);
        }

        var exempt = new List<string>();
        var rawExempt = reader.Strings(item, at, "awayKickExempt", 16, 64);
        for (int i = 0; i < rawExempt.Count; i++)
        {
            var role = RoleNames.Normalize(rawExempt[i], out var problem);
            if (role == null)
                reader.Error($"{at}.awayKickExempt[{i}]", problem!);
            else if (!exempt.Contains(role))
                exempt.Add(role);
        }

        var saveTo = reader.Choice(item, at, "saveTo", SaveTarget.Source, ("source", SaveTarget.Source), ("local", SaveTarget.Local), ("none", SaveTarget.None));
        double autosave = reader.Number(item, at, "autosaveMinutes", 0, 0, 24 * 60);
        bool saveOnStop = reader.Bool(item, at, "saveOnStop", true);
        if (source != null && saveTo == SaveTarget.Source && (autosave > 0 || saveOnStop))
        {
            if (source.Kind == WorldSourceKind.Preset)
                reader.Error(at + ".saveTo", "a preset has no source to save back to, use \"local\" or \"none\" (or turn saveOnStop off)");
            else if (source.Kind == WorldSourceKind.Published)
                reader.Error(at + ".saveTo", "a server doesn't save over a published world, use \"local\" or \"none\" (or turn saveOnStop off)");
        }

        int? port = null;
        if (ConfigReader.Has(item, "port", out _))
        {
            int value = reader.Whole(item, at, "port", 0, 1024, 65535);
            if (value > 0)
                port = value;
        }

        var restart = RestartPolicy.Default;
        if (ConfigReader.Has(item, "restart", out var restartElement))
        {
            string rat = at + ".restart";
            if (reader.Object(restartElement, rat, "whenEmptyMinutes", "everyHours", "onCrash"))
            {
                restart = new RestartPolicy(
                    reader.Number(restartElement, rat, "whenEmptyMinutes", 0, 0, 7 * 24 * 60),
                    reader.Number(restartElement, rat, "everyHours", 0, 0, 24 * 365),
                    reader.Choice(restartElement, rat, "onCrash", CrashPolicy.Restart, ("restart", CrashPolicy.Restart), ("exit", CrashPolicy.Exit),
                        ("keepClosed", CrashPolicy.KeepClosed)));
            }
        }

        var entry = new WorldEntry
        {
            Number = number,
            Enabled = reader.Bool(item, at, "enabled", true),
            Source = source ?? new WorldSource(WorldSourceKind.Preset, "Grid"),
            Name = name,
            Description = reader.String(item, at, "description", string.Empty, 512)!,
            Tags = tags,
            Access = access,
            Group = string.IsNullOrWhiteSpace(group) ? null : group.Trim(),
            MaxUsers = reader.Whole(item, at, "maxUsers", 16, 1, MaxUsersCap),
            Hidden = reader.Bool(item, at, "hidden", false),
            Mode = mode,
            Mature = reader.Bool(item, at, "mature", false),
            DefaultRole = defaultRole,
            Roles = ReadPeopleRoles(reader, item, "roles", at),
            AwayKickMinutes = reader.Number(item, at, "awayKickMinutes", 0, 0, 24 * 60),
            AwayKickExempt = exempt,
            AutosaveMinutes = autosave,
            SaveOnStop = saveOnStop,
            SaveTo = saveTo,
            Restart = restart,
            Invite = ReadAccounts(reader, item, at, "invite"),
            Port = port is { } p ? (ushort)p : null,
        };
        return source == null ? null : entry;
    }

    private static string? FolderSetting(ConfigReader reader, JsonElement obj, string path, string name, string baseFolder)
    {
        var text = reader.String(obj, path, name, null, 1024);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return PathOf(reader, ConfigReader.Join(path, name), baseFolder, text);
    }

    private static string? PathOf(ConfigReader reader, string at, string baseFolder, string text)
    {
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(text) ? text : Path.Combine(baseFolder, text));
        }
        catch (Exception ex)
        {
            reader.Error(at, $"'{text}' is not a usable path ({ex.Message})");
            return null;
        }
    }

    private static string Folder(string baseFolder, string name) => Path.GetFullPath(Path.Combine(baseFolder, name));

    // example.com or *.example.com, lowercased, no scheme, port or path - xlinka
    public static string? HostPattern(string? raw)
    {
        var text = raw?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(text) || text.Length > 253)
            return null;
        string rest = text.StartsWith("*.", StringComparison.Ordinal) ? text.Substring(2) : text;
        if (rest.Length == 0 || rest.StartsWith('.') || rest.EndsWith('.') || rest.Contains(".."))
            return null;
        foreach (char c in rest)
        {
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.'))
                return null;
        }
        return text;
    }
}
