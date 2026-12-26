// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Lumora.Core.Feedback;

// scrubs a log before it leaves the machine. the service scrubs it again, this half means nothing personal is ever on
// the wire. order matters: secrets and emails first so a name inside one can't half blank it, folders before names so
// the path keeps its shape, hex before the base64 guess -xlinka
public sealed class FeedbackBlanker
{
    public const string You = "<you>";
    public const string Someone = "<someone>";
    public const string Address = "<address>";
    public const string Session = "S-<session>";
    public const string Email = "<email>";
    public const string Key = "<key>";
    public const string Machine = "<machine>";

    // a key shorter than this is too easy to mistake for a word or a path
    private const int RandomRunMin = 24;
    private const int ShortName = 3;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private const RegexOptions Fixed = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex Bearer = new(@"(?i)\b(bearer)\s+[A-Za-z0-9\-._~+/]{8,}=*", Fixed, Patience);
    private static readonly Regex Jwt = new(@"\beyJ[A-Za-z0-9_\-]{4,}\.[A-Za-z0-9_\-]{4,}\.[A-Za-z0-9_\-]*", Fixed, Patience);
    private static readonly Regex SecretPair = new(
        @"(?i)\b(access_token|refresh_token|id_token|token|api_?key|secret|client_secret|password|passwd|pwd|sig|signature|auth|x-amz-signature|x-amz-credential|x-amz-security-token)=([^\s&""',;)\]}]+)",
        Fixed, Patience);
    private static readonly Regex SecretJson = new(
        @"(?i)(""(?:access_?token|refresh_?token|id_?token|token|api_?key|secret|password|signature|auth)""\s*:\s*"")([^""]+)("")",
        Fixed, Patience);
    private static readonly Regex Mail = new(
        @"(?<![\w.%+\-])[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}(?![\w\-])", Fixed, Patience);
    // drive letter, Users, the folder name. quoted json paths come doubled
    private static readonly Regex WindowsHome = new(
        @"(?i)\b([A-Z]:(?:\\\\|\\|/)+Users(?:\\\\|\\|/)+)([^\\/:*?""<>|\s']+)", Fixed, Patience);
    // /home, /var/home on the image based distros, removable drives under /run/media and /media, and the same through
    // the Wine drive letter. not inside a url, a path there starts after a word
    private static readonly Regex UnixHome = new(
        @"(?<![\w.\-])((?:[A-Za-z]:)?(?:\\\\|\\|/)(?:home|var(?:\\\\|\\|/)home|run(?:\\\\|\\|/)media|media|Users)(?:\\\\|\\|/))([^\\/\s'"":<>|]+)",
        Fixed, Patience);
    private static readonly Regex SessionId = new(
        @"\bS-[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\b", Fixed, Patience);
    // a word just before means a version like v1.2.3.4, a dot or digit after means a longer dotted number
    private static readonly Regex Ipv4 = new(@"(?<![\w.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![\w]|\.\d)", Fixed, Patience);
    // all eight groups, or shortened with :: which a clock time never has
    private static readonly Regex Ipv6 = new(
        @"(?<![\w:.])(?:(?:[0-9A-Fa-f]{1,4}:){7}[0-9A-Fa-f]{1,4}|(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){0,6})?::(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){0,6})?)(?![\w:])",
        Fixed, Patience);
    private static readonly Regex SteamId = new(@"(?<!\d)7656119\d{10}(?!\d)", Fixed, Patience);
    private static readonly Regex LongHex = new(@"(?<![0-9A-Za-z])[0-9A-Fa-f]{32,}(?![0-9A-Za-z])", Fixed, Patience);
    private static readonly Regex GuidInside = new(@"[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}", Fixed, Patience);
    private static readonly Regex Base64Run = new(@"(?<![A-Za-z0-9+/_\-])[A-Za-z0-9+/_\-]{24,}=*(?![A-Za-z0-9+/_\-=])", Fixed, Patience);

    // our own lines that name people, so the last run's crowd gets blanked too, not only whoever is here now
    private static readonly Regex Arrived = new(
        @"User added to world: ([^\r\n]+?) (?:Auth|Local|Reserved|User\[\d{3}\]):[0-9A-F]{14}\r?$", Fixed | RegexOptions.Multiline, Patience);
    private static readonly Regex Left = new(@"User removed from world: ([^\r\n]+?)\r?$", Fixed | RegexOptions.Multiline, Patience);
    private static readonly Regex Identity = new(
        @"Engine: local identity is now '([^\r\n']+)' \((?:account|guest|server|no host token)\)", Fixed, Patience);
    private static readonly Regex StoreName = new(@"SteamManager: Initialized \(AppId=\d+, User=([^\r\n]+)\)\r?$", Fixed | RegexOptions.Multiline, Patience);

    // the placeholders, the level tags and the stock login names nobody picked. a login called User or a Deck's deck
    // would blank every user and every Steam Deck in the log, the folders still go by the path rules
    private static readonly HashSet<string> Untouchable = new(StringComparer.OrdinalIgnoreCase)
    {
        "you", "someone", "address", "session", "email", "key", "machine",
        "log", "warn", "error", "debug", "null", "none", "unknown", "guest",
        "user", "admin", "administrator", "owner", "root", "deck", "steamuser", "default", "public",
    };

    private static readonly HashSet<string> SharedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Public", "Default", "Default User", "All Users", "Shared",
    };

    private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private readonly string? _machine;
    private readonly Regex? _machineKeys;
    private readonly Regex? _home;
    private Regex? _names;
    private Regex? _quotedNames;
    private Regex? _machineName;

    public FeedbackBlanker(IEnumerable<string?> ownNames, IEnumerable<string?> otherNames, string? machineName = null,
        string? homeFolder = null, IEnumerable<string?>? machineKeys = null)
    {
        foreach (var name in ownNames)
            AddName(name, own: true);
        foreach (var name in otherNames)
            AddName(name, own: false);
        _machine = string.IsNullOrWhiteSpace(machineName) || machineName.Trim().Length < ShortName ? null : machineName.Trim();
        var keys = (machineKeys ?? Array.Empty<string?>()).Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => Regex.Escape(key!.Trim())).ToList();
        if (keys.Count > 0)
            _machineKeys = new Regex(string.Join('|', keys), RegexOptions.CultureInvariant, Patience);
        if (!string.IsNullOrWhiteSpace(homeFolder))
            _home = HomeOf(homeFolder.Trim());
    }

    // picks names out of our own log lines. run it over every log going out before blanking any of them
    public void Learn(string text)
    {
        foreach (Match match in Arrived.Matches(text))
            AddName(match.Groups[1].Value, own: false);
        foreach (Match match in Left.Matches(text))
            AddName(match.Groups[1].Value, own: false);
        foreach (Match match in Identity.Matches(text))
            AddName(match.Groups[1].Value, own: true);
        foreach (Match match in StoreName.Matches(text))
            AddName(match.Groups[1].Value, own: true);
    }

    public string Blank(string text, out int count)
    {
        int found = 0;
        string Swap(Regex regex, string input, MatchEvaluator evaluator) => regex.Replace(input, evaluator);
        string Flat(Regex regex, string input, string with) => regex.Replace(input, _ =>
        {
            found++;
            return with;
        });

        text = Swap(Bearer, text, m => { found++; return m.Groups[1].Value + " " + Key; });
        text = Flat(Jwt, text, Key);
        text = Swap(SecretPair, text, m =>
        {
            if (m.Groups[2].Value == Key)
                return m.Value;
            found++;
            return m.Groups[1].Value + "=" + Key;
        });
        text = Swap(SecretJson, text, m =>
        {
            if (m.Groups[2].Value == Key)
                return m.Value;
            found++;
            return m.Groups[1].Value + Key + m.Groups[3].Value;
        });
        text = Flat(Mail, text, Email);

        if (_home != null)
            text = Swap(_home, text, m => { found++; return HomeSwap(m.Value); });
        text = Swap(WindowsHome, text, m => Folder(m, ref found));
        text = Swap(UnixHome, text, m => Folder(m, ref found));

        if (_machineKeys != null)
            text = Flat(_machineKeys, text, Machine);
        if (_machine != null)
        {
            _machineName ??= new Regex(@"(?<![\p{L}\p{N}_\-])" + Regex.Escape(_machine) + @"(?![\p{L}\p{N}_\-])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Patience);
            text = Flat(_machineName, text, Machine);
        }

        BuildNames();
        if (_names != null)
            text = Swap(_names, text, m => { found++; return _own.Contains(m.Value) ? You : Someone; });
        if (_quotedNames != null)
            text = Swap(_quotedNames, text, m => { found++; return _own.Contains(m.Value) ? You : Someone; });

        text = Flat(SessionId, text, Session);
        text = Swap(Ipv4, text, m => Ip4(m, ref found));
        text = Swap(Ipv6, text, m => Ip6(m, ref found));
        text = Flat(SteamId, text, Key);
        text = Flat(LongHex, text, Key);
        text = Swap(Base64Run, text, m =>
        {
            if (!LooksRandom(m.Value))
                return m.Value;
            found++;
            return Key;
        });

        count = found;
        return text;
    }

    private void AddName(string? name, bool own)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;
        name = name.Trim();
        if (Untouchable.Contains(name) || name.All(char.IsDigit) || name.All(c => !char.IsLetterOrDigit(c)))
            return;
        if (own)
        {
            _own.Add(name);
            _others.Remove(name);
        }
        else if (!_own.Contains(name))
        {
            _others.Add(name);
        }
        _names = null;
        _quotedNames = null;
    }

    // this machine's own home folder written any of the ways a log writes a path, the folder name is the person's
    // name more often than not so it gets blanked on its own too
    private Regex? HomeOf(string home)
    {
        home = home.TrimEnd('\\', '/');
        if (home.Length < 3)
            return null;
        string name = Path.GetFileName(home.Replace('\\', '/'));
        if (!string.IsNullOrEmpty(name) && !name.Contains(':'))
            AddName(name, own: true);
        var forms = new[] { home.Replace('\\', '/'), home.Replace('/', '\\'), home.Replace('/', '\\').Replace("\\", "\\\\") }
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(form => form.Length).Select(Regex.Escape);
        return new Regex("(?:" + string.Join('|', forms) + @")(?![^\\/\s'"":<>|])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Patience);
    }

    // the same folder with its last part swapped, separators kept
    private static string HomeSwap(string home)
    {
        int cut = home.LastIndexOfAny(new[] { '\\', '/' });
        return cut < 0 ? You : home[..(cut + 1)] + You;
    }

    private static string Folder(Match match, ref int found)
    {
        string name = match.Groups[2].Value;
        if (SharedFolders.Contains(name) || name.StartsWith('<'))
            return match.Value;
        found++;
        return match.Groups[1].Value + You;
    }

    // loopback and the any address say nothing about anyone and help reading a connection problem
    private static string Ip4(Match match, ref int found)
    {
        for (int i = 1; i <= 4; i++)
        {
            if (int.Parse(match.Groups[i].Value) > 255)
                return match.Value;
        }
        if (match.Groups[1].Value == "127" || match.Value is "0.0.0.0" or "255.255.255.255")
            return match.Value;
        found++;
        return Address;
    }

    private static string Ip6(Match match, ref int found)
    {
        string value = match.Value;
        int groups = value.Split(':', StringSplitOptions.RemoveEmptyEntries).Length;
        if (value is "::" or "::1" || groups < 2)
            return value;
        found++;
        return Address;
    }

    private void BuildNames()
    {
        if (_names != null || _quotedNames != null || (_own.Count == 0 && _others.Count == 0))
            return;
        var all = _own.Concat(_others).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(name => name.Length).ToList();
        var longOnes = all.Where(name => name.Length >= ShortName).Select(Regex.Escape).ToList();
        var shortOnes = all.Where(name => name.Length < ShortName).Select(Regex.Escape).ToList();
        // case blind for everyone, a name typed in another case is still that person. a name that happens to be a
        // common word costs some readable text, a leaked name costs more
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
        if (longOnes.Count > 0)
            _names = new Regex(@"(?<![<\p{L}\p{N}_])(?:" + string.Join('|', longOnes) + @")(?![>\p{L}\p{N}_])", options, Patience);
        // two letters only when quoted, anywhere else they'd eat half the log
        if (shortOnes.Count > 0)
            _quotedNames = new Regex(@"(?<=['""])(?:" + string.Join('|', shortOnes) + @")(?=['""])", options, Patience);
    }

    // a key has every kind of character mixed through it. words, paths, file names and identifiers are mostly made of
    // words, long numbers and ids, so a run that is mostly those is left alone. slashes count as nothing either way, a
    // path is wordy all along and a key's slashes are as random as the rest
    public static bool LooksRandom(string run)
    {
        string body = run.TrimEnd('=');
        if (body.Length < RandomRunMin)
            return false;
        bool upper = false, lower = false;
        foreach (char c in body)
        {
            upper |= c is >= 'A' and <= 'Z';
            lower |= c is >= 'a' and <= 'z';
        }
        if (!upper || !lower)
            return false;

        int wordy = 0;
        foreach (Match id in GuidInside.Matches(body))
            wordy += id.Length;
        string rest = GuidInside.Replace(body, "-");
        int i = 0;
        while (i < rest.Length)
        {
            char c = rest[i];
            int start = i;
            if (c is >= 'A' and <= 'Z')
            {
                // a capital then three lowercase is a word, five capitals in a row an acronym
                i++;
                int lowerStart = i;
                while (i < rest.Length && rest[i] is >= 'a' and <= 'z')
                    i++;
                if (i - lowerStart >= 3)
                {
                    wordy += i - start;
                }
                else if (i == lowerStart)
                {
                    while (i < rest.Length && rest[i] is >= 'A' and <= 'Z')
                        i++;
                    if (i - start >= 5)
                        wordy += i - start;
                }
            }
            else if (c is >= 'a' and <= 'z')
            {
                while (i < rest.Length && rest[i] is >= 'a' and <= 'z')
                    i++;
                if (i - start >= 4)
                    wordy += i - start;
            }
            else if (c is >= '0' and <= '9')
            {
                while (i < rest.Length && rest[i] is >= '0' and <= '9')
                    i++;
                if (i - start >= 4)
                    wordy += i - start;
            }
            else
            {
                i++;
            }
        }
        return wordy * 2 < body.Length;
    }
}
