// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Lumora.Core.Logging;

namespace Lumora.Core.Localization;

public readonly struct LocaleInfo
{
    public readonly string Code;
    public readonly string NativeName;
    public readonly int MessageCount;

    public LocaleInfo(string code, string nativeName, int messageCount)
    {
        Code = code;
        NativeName = nativeName;
        MessageCount = messageCount;
    }
}

public static class LocaleManager
{
    public const string BaseLocale = "en";

    // written straight to the shared config store, not EngineSettings, like the colour swatches
    // machine preference that must survive a crash, not a preview value waiting on the exit screen's Commit
    public const string SettingsKey = "Engine.Interface.Locale";

    private const string LocaleFolder = "Locale";
    private const string BuiltInPrefix = "Lumora.Locale.";

    private static readonly object _lock = new();
    private static readonly Dictionary<string, Dictionary<string, string>> _tables =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> _nativeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "English",
        [PseudoLocale.Code] = "Pseudo (test)",
    };
    private static readonly List<LocaleInfo> _available = new();

    private static bool _loaded;
    private static string _current = BaseLocale;

    // after the locale changes and its tables are loaded. anything holding resolved text re-resolves here, nothing polls
    public static event Action? Changed;

    public static string CurrentLocale
    {
        get
        {
            EnsureLoaded();
            return _current;
        }
    }

    public static IReadOnlyList<LocaleInfo> Available
    {
        get
        {
            EnsureLoaded();
            return _available;
        }
    }

    public static void Reload()
    {
        lock (_lock)
        {
            _loaded = false;
            _english = null;
        }
        EnsureLoaded();
        Changed?.Invoke();
    }

    private static Dictionary<string, string>? _english;
    private static string? _englishFor;

    // a line shown on this machine back to its English, for code that only ever gets the shown text
    // lines with arguments or plural forms never match, they come back null
    public static string? EnglishOf(string? shown)
    {
        if (string.IsNullOrEmpty(shown))
            return null;
        EnsureLoaded();
        lock (_lock)
        {
            string lookup = LookupLocaleUnlocked;
            if (string.Equals(lookup, BaseLocale, StringComparison.OrdinalIgnoreCase))
                return shown;
            if (_english == null || !string.Equals(_englishFor, lookup, StringComparison.OrdinalIgnoreCase))
            {
                _english = new Dictionary<string, string>(StringComparer.Ordinal);
                _englishFor = lookup;
                if (_tables.TryGetValue(BaseLocale, out var baseTable))
                {
                    foreach (var code in new[] { MainLanguage(lookup), lookup })
                    {
                        if (!_tables.TryGetValue(code, out var table))
                            continue;
                        foreach (var pair in table)
                        {
                            if (baseTable.TryGetValue(pair.Key, out var line))
                                _english[pair.Value] = line;
                        }
                    }
                }
            }
            return _english.TryGetValue(shown!, out var found) ? found : null;
        }
    }

    // every loaded line to its key, matched by the string object and not the text
    // a shown line thats still one of those objects came straight from Resolve, whatever language was on then - xlinka
    internal static Dictionary<string, string> KeysByLine()
    {
        EnsureLoaded();
        lock (_lock)
        {
            int count = 0;
            foreach (var table in _tables.Values)
                count += table.Count;
            var keys = new Dictionary<string, string>(count, ReferenceEqualityComparer.Instance);
            foreach (var table in _tables.Values)
            {
                foreach (var pair in table)
                {
                    // every empty line is the same string object, so it cant point back at one key
                    if (pair.Value.Length > 0)
                        keys[pair.Value] = pair.Key;
                }
            }
            return keys;
        }
    }

    public static void LoadJson(string? json, string? sourceName = null)
    {
        if (string.IsNullOrWhiteSpace(json))
            return;
        EnsureLoaded();
        lock (_lock)
        {
            if (!Ingest(json!, sourceName ?? "memory"))
                return;
            _english = null;
            RebuildAvailable();
            if (!_tables.ContainsKey(_current) && !string.Equals(_current, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase))
                _current = BaseLocale;
        }
    }

    public static bool SetLocale(string? code)
    {
        EnsureLoaded();
        string wanted = string.IsNullOrWhiteSpace(code) ? BaseLocale : code!.Trim();
        lock (_lock)
        {
            if (!_tables.ContainsKey(wanted) && !string.Equals(wanted, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(_current, wanted, StringComparison.OrdinalIgnoreCase))
                return true;
            _current = wanted;
        }
        try
        {
            Settings.WriteValue(SettingsKey, wanted);
        }
        catch (Exception ex)
        {
            Logger.Warn($"LocaleManager: could not persist the language choice: {ex.Message}");
        }
        Changed?.Invoke();
        return true;
    }

    public static int IndexOf(string? code)
    {
        EnsureLoaded();
        for (int i = 0; i < _available.Count; i++)
        {
            if (string.Equals(_available[i].Code, code, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    public static bool HasKey(string code, string key)
    {
        EnsureLoaded();
        lock (_lock)
        {
            if (string.Equals(code, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase))
                code = BaseLocale;
            return _tables.TryGetValue(code, out var table) && table.ContainsKey(key);
        }
    }

    public static int MessageCount(string code)
    {
        EnsureLoaded();
        lock (_lock)
        {
            if (string.Equals(code, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase))
                code = BaseLocale;
            return _tables.TryGetValue(code, out var table) ? table.Count : 0;
        }
    }

    public static string Resolve(in LocaleText text)
    {
        if (!text.IsKey)
            return LocaleFormat.Format(text.Fallback ?? string.Empty, text.Args, BaseLocale);

        if (!TryFindLine(text.Key!, out var pattern, out var language))
        {
            pattern = string.IsNullOrEmpty(text.Fallback) ? text.Key! : text.Fallback!;
            language = BaseLocale;
        }
        return FormatLine(pattern, language, text.Args);
    }

    // the English line whatever this machine reads, the text a world keeps under a translated field so every machine
    // saves and sends the same thing
    public static string ResolveEnglish(in LocaleText text)
    {
        string pattern;
        if (!text.IsKey)
        {
            pattern = text.Fallback ?? string.Empty;
        }
        else
        {
            EnsureLoaded();
            lock (_lock)
                pattern = Lookup(BaseLocale, text.Key!) ?? (string.IsNullOrEmpty(text.Fallback) ? text.Key! : text.Fallback!);
        }
        return LocaleFormat.Format(pattern, text.Args, BaseLocale);
    }

    // this machine's line for a key, its language then that language without the region so pt-BR reads pt, then
    // English. language is the table it came from, plural forms follow that one
    public static bool TryFindLine(string? key, out string pattern, out string language)
    {
        pattern = string.Empty;
        language = BaseLocale;
        if (string.IsNullOrEmpty(key))
            return false;
        EnsureLoaded();
        lock (_lock)
        {
            string lookup = LookupLocaleUnlocked;
            if (Lookup(lookup, key!) is { } own)
            {
                pattern = own;
                language = lookup;
                return true;
            }
            string main = MainLanguage(lookup);
            if (!string.Equals(main, lookup, StringComparison.OrdinalIgnoreCase) && Lookup(main, key!) is { } plain)
            {
                pattern = plain;
                language = main;
                return true;
            }
            if (Lookup(BaseLocale, key!) is { } english)
            {
                pattern = english;
                return true;
            }
        }
        return false;
    }

    // formats a line found for this machine. pseudo mangles the PATTERN before args land, so user names and numbers
    // stay readable
    public static string FormatLine(string? pattern, string? language, object?[]? args)
    {
        string line = pattern ?? string.Empty;
        if (IsPseudo)
            line = PseudoLocale.Transform(line);
        return LocaleFormat.Format(line, args, language ?? BaseLocale);
    }

    public static bool IsPseudo
    {
        get
        {
            EnsureLoaded();
            lock (_lock)
                return string.Equals(_current, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase);
        }
    }

    // the table this machine reads lines from, pseudo reads English
    public static string LookupLocale
    {
        get
        {
            EnsureLoaded();
            lock (_lock)
                return LookupLocaleUnlocked;
        }
    }

    private static string LookupLocaleUnlocked
        => string.Equals(_current, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase) ? BaseLocale : _current;

    // de-AT -> de, pt_BR -> pt, lower case
    public static string MainLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return BaseLocale;
        string trimmed = code!.Trim();
        int cut = trimmed.IndexOfAny(RegionSeparators);
        return (cut > 0 ? trimmed.Substring(0, cut) : trimmed).ToLowerInvariant();
    }

    private static readonly char[] RegionSeparators = { '-', '_' };

    private static string? Lookup(string code, string key)
        => _tables.TryGetValue(code, out var table) && table.TryGetValue(key, out var value) ? value : null;

    private static void EnsureLoaded()
    {
        lock (_lock)
        {
            if (_loaded)
                return;
            _loaded = true;
            _tables.Clear();

            foreach (var directory in ResolveDirectories())
                LoadDirectory(directory);
            LoadBuiltIn();

            if (!_tables.ContainsKey(BaseLocale))
                _tables[BaseLocale] = new Dictionary<string, string>(StringComparer.Ordinal);

            RebuildAvailable();

            string stored = ReadStoredLocale();
            _current = _tables.ContainsKey(stored) || string.Equals(stored, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase)
                ? stored
                : BaseLocale;
        }
    }

    private static string ReadStoredLocale()
    {
        try
        {
            var stored = Settings.ReadValue(SettingsKey, string.Empty);
            return string.IsNullOrWhiteSpace(stored) ? BaseLocale : stored.Trim();
        }
        catch
        {
            return BaseLocale;
        }
    }

    // user overrides first, the loader is first-wins per key so a dropped-in file beats the shipped table
    private static IEnumerable<string> ResolveDirectories()
    {
        string? user = null;
        try
        {
            user = Persistence.PathResolver.Resolve(LocaleFolder);
        }
        catch
        {
            user = null;
        }
        if (!string.IsNullOrEmpty(user))
            yield return user!;

        // source tree Locale folder beside the game project, edited tables show on the next reload without a rebuild
        // exports have no such folder and use the built-in copies
        var root = Engine.Current?.ResourceRoot;
        if (!string.IsNullOrWhiteSpace(root))
            yield return Path.Combine(root!, "..", LocaleFolder);
    }

    // loaded after the folders, first-wins per key so a dropped-in file beats the built-in tables
    private static void LoadBuiltIn()
    {
        var assembly = typeof(LocaleManager).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(BuiltInPrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                using var stream = assembly.GetManifestResourceStream(name);
                if (stream == null)
                    continue;
                using var reader = new StreamReader(stream);
                Ingest(reader.ReadToEnd(), name.Substring(BuiltInPrefix.Length, name.Length - BuiltInPrefix.Length - 5));
            }
            catch (Exception ex)
            {
                Logger.Warn($"LocaleManager: built-in table '{name}' did not load: {ex.Message}");
            }
        }
    }

    private static void LoadDirectory(string directory)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(directory))
                return;
            files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex)
        {
            Logger.Warn($"LocaleManager: could not scan '{directory}': {ex.Message}");
            return;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < files.Length; i++)
            LoadFile(files[i]);
    }

    private static void LoadFile(string path)
    {
        try
        {
            Ingest(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception ex)
        {
            Logger.Warn($"LocaleManager: '{Path.GetFileName(path)}' did not load: {ex.Message}");
        }
    }

    private static bool Ingest(string json, string fallbackCode)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            string code = root.TryGetProperty("localeCode", out var codeElement) && codeElement.ValueKind == JsonValueKind.String
                ? codeElement.GetString() ?? string.Empty
                : fallbackCode;
            if (string.IsNullOrWhiteSpace(code))
                return false;

            if (root.TryGetProperty("nativeName", out var nameElement) && nameElement.ValueKind == JsonValueKind.String)
            {
                var native = nameElement.GetString();
                if (!string.IsNullOrWhiteSpace(native))
                    _nativeNames[code] = native!;
            }

            if (!root.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Object)
                return false;

            if (!_tables.TryGetValue(code, out var table))
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                _tables[code] = table;
            }

            foreach (var message in messages.EnumerateObject())
            {
                if (message.Value.ValueKind != JsonValueKind.String)
                    continue;
                // first table wins, an earlier user override isn't clobbered by the shipped one
                if (!table.ContainsKey(message.Name))
                    table[message.Name] = message.Value.GetString() ?? string.Empty;
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn($"LocaleManager: locale '{fallbackCode}' did not parse: {ex.Message}");
            return false;
        }
    }

    private static void RebuildAvailable()
    {
        _available.Clear();
        int baseCount = _tables.TryGetValue(BaseLocale, out var baseTable) ? baseTable.Count : 0;
        _available.Add(new LocaleInfo(BaseLocale, NativeNameOf(BaseLocale), baseCount));

        var codes = new List<string>(_tables.Keys);
        codes.Sort(StringComparer.OrdinalIgnoreCase);
        foreach (var code in codes)
        {
            if (string.Equals(code, BaseLocale, StringComparison.OrdinalIgnoreCase)
                || string.Equals(code, PseudoLocale.Code, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            _available.Add(new LocaleInfo(code, NativeNameOf(code), _tables[code].Count));
        }

        // pseudo locale is generated from en, never shipped as a file, always last
        _available.Add(new LocaleInfo(PseudoLocale.Code, NativeNameOf(PseudoLocale.Code), baseCount));
    }

    private static string NativeNameOf(string code)
        => _nativeNames.TryGetValue(code, out var name) ? name : code;
}
