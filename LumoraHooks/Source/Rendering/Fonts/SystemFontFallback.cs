// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

// use system font matching, load shared assets on workers and retain them for the session - xlinka
// main thread except system lookups and load callbacks - xlinka
internal sealed class SystemFontFallback : IFontFallbackSource, IAssetRequester
{
    public static readonly SystemFontFallback Instance = new();

    private enum Script { Other, Cjk, Hangul, Thai, Indic, Emoji }

    private sealed class Face
    {
        public required string Path;
        public bool Automatic;
        public FontAsset? Asset;
        public volatile bool Ready;
        public volatile bool Failed;
    }

    private readonly object _gate = new();
    private readonly List<Face> _faces = new();
    private readonly Dictionary<string, Face> _byPath = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private volatile FontFallback.Selection _selection = FontFallback.Selected;
    // codepoint -> the face that draws it, null = nothing on this machine does
    private readonly ConcurrentDictionary<int, Face?> _answers = new();
    // codepoint -> the face it waits on while that loads
    private readonly Dictionary<int, Face> _waiting = new();
    private readonly Dictionary<Script, Face> _loading = new();
    // codepoints whose system lookup hasn't come back yet, and the scripts being looked up
    private readonly HashSet<int> _asking = new();
    private readonly HashSet<Script> _lookingUp = new();
    private AssetManager? _manager;
    private int _generation;

    public int Generation => Volatile.Read(ref _generation);

    public bool SupportsFile(string path) => Usable(path);

    public FontAsset? CachedFontFor(int codepoint) =>
        ReferenceEquals(_selection, FontFallback.Selected) && _answers.TryGetValue(codepoint, out var face)
            && face is { Ready: true } ? face.Asset : null;

    // a file this fallback loads, its hook skips the Latin warm-up since nothing draws Latin from it
    public static bool IsFace(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        lock (Instance._gate)
            return Instance._byPath.ContainsKey(Normal(path));
    }

    public FontAsset? FontFor(int codepoint)
    {
        var manager = Lumora.Core.Engine.Current?.AssetManager;
        if (manager == null)
            return null;
        if (ReferenceEquals(manager, _manager) && CachedFontFor(codepoint) is { } cached)
            return cached;
        lock (_gate)
        {
            if (!ReferenceEquals(manager, _manager))
                Reset(manager);
            var selection = FontFallback.Selected;
            if (!ReferenceEquals(_selection, selection))
            {
                ClearAnswers();
                _selection = selection;
            }
            StartTicking();

            if (_answers.TryGetValue(codepoint, out var answered))
            {
                if (answered == null)
                    return null;
                if (answered.Ready)
                    return answered.Asset;
                _answers.TryRemove(codepoint, out _);
            }

            var script = ScriptOf(codepoint);
            Face? preferred = script is Script.Cjk or Script.Hangul
                ? Preferred(selection.Cjk, codepoint, manager) : null;
            preferred ??= Preferred(selection.General, codepoint, manager);
            if (preferred != null)
            {
                if (!preferred.Ready)
                {
                    _waiting[codepoint] = preferred;
                    return null;
                }
                _answers[codepoint] = preferred;
                _waiting.Remove(codepoint);
                return preferred.Asset;
            }

            foreach (var face in _faces)
            {
                if (face.Automatic && face.Ready && Has(face, codepoint))
                {
                    _answers[codepoint] = face;
                    _waiting.Remove(codepoint);
                    return face.Asset;
                }
            }

            // a face for this script is on its way, wait for it before querying the system again
            if (_loading.TryGetValue(script, out var loading) && !loading.Ready && !loading.Failed)
            {
                _waiting[codepoint] = loading;
                return null;
            }

            // the system lookup runs off the main thread since the first one warms the platforms own font fallback,
            // 19 ms once. one per script at a time, the rest retry on the reshape it causes -xlinka
            if (_asking.Contains(codepoint))
                return null;
            _asking.Add(codepoint);
            _waiting.Remove(codepoint);
            if (_lookingUp.Add(script))
                Task.Run(() => Resolve(codepoint, script, manager, selection));
            return null;
        }
    }

    // Reserve the path before RequestAsset, which can call back synchronously.
    private Face? Preferred(string path, int codepoint, AssetManager manager)
    {
        if (path.Length == 0)
            return null;
        if (!_byPath.TryGetValue(path, out var face))
        {
            face = new Face { Path = path };
            _byPath.Add(path, face);
            _faces.Add(face);
            Task.Run(() => Load(manager, face));
        }
        return face.Failed || (face.Ready && !Has(face, codepoint)) ? null : face;
    }

    private void Load(AssetManager manager, Face face)
    {
        try
        {
            if (!face.Automatic && !Usable(face.Path))
                throw new InvalidDataException("Missing font or unsupported outlines");
            manager.RequestAsset<FontAsset>(new Uri(face.Path), this);
        }
        catch (Exception ex)
        {
            lock (_gate)
                face.Failed = true;
            Interlocked.Increment(ref _generation);
            Lumora.Core.Logging.Logger.Warn($"SystemFontFallback: could not open '{face.Path}' ({ex.Message})");
        }
    }

    private static readonly object LookupGate = new();

    private void Resolve(int codepoint, Script script, AssetManager manager, FontFallback.Selection selection)
    {
        string? path = null;
        try
        {
            lock (LookupGate)
                path = Lookup(codepoint, script);
        }
        catch (Exception)
        {
        }
        Face? load = null;
        lock (_gate)
        {
            if (!ReferenceEquals(manager, _manager) || !ReferenceEquals(selection, _selection))
                return;
            _lookingUp.Remove(script);
            _asking.RemoveWhere(cp => ScriptOf(cp) == script);
            if (path == null)
                _answers[codepoint] = null;
            else if (_byPath.TryGetValue(Normal(path), out var known))
            {
                known.Automatic = true;
                if (!known.Ready && !known.Failed)
                    _waiting[codepoint] = known;
                else if (!known.Ready || !Has(known, codepoint))
                    _answers[codepoint] = null;
            }
            else
            {
                load = new Face { Path = path, Automatic = true };
                _faces.Add(load);
                _byPath[Normal(path)] = load;
                _loading[script] = load;
                _waiting[codepoint] = load;
            }
        }
        if (load != null)
        {
            Lumora.Core.Logging.Logger.Log($"SystemFontFallback: U+{codepoint:X4} ({script}) draws from '{path}'");
            Load(manager, load);
        }
        Interlocked.Increment(ref _generation);
    }

    public bool Pending(int codepoint)
    {
        lock (_gate)
        {
            if (_asking.Contains(codepoint) || (_waiting.TryGetValue(codepoint, out var face) && !face.Ready && !face.Failed))
                return true;
            return _answers.TryGetValue(codepoint, out var answered) && answered?.Asset?.Hook is FontAssetHook hook
                && hook.IsQueued(codepoint);
        }
    }

    private const int LandedPerFrame = 64;
    private bool _ticking;

    // glyphs the fallback thread finished go into their atlases at the top of each frame
    private void StartTicking()
    {
        if (_ticking || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _ticking = true;
        tree.ProcessFrame += Tick;
    }

    private void Tick()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("SystemFontFallback");
        lock (_gate)
            foreach (var face in _faces)
                if (face.Ready && face.Asset?.Hook is FontAssetHook hook)
                    hook.ApplyDrawn(LandedPerFrame);
    }

    private void Reset(AssetManager manager)
    {
        _manager = manager;
        _faces.Clear();
        _byPath.Clear();
        ClearAnswers();
    }

    private void ClearAnswers()
    {
        _answers.Clear();
        _waiting.Clear();
        _loading.Clear();
        _asking.Clear();
        _lookingUp.Clear();
    }

    void IAssetRequester.AssignAsset(Asset asset)
    {
        if (asset is not FontAsset font || font.AssetURL == null)
            return;
        lock (_gate)
            if (_byPath.TryGetValue(Normal(font.AssetURL.LocalPath), out var face))
                face.Asset = font;
    }

    void IAssetRequester.AssetLoadStateUpdated(Asset asset)
    {
        if (asset is not FontAsset font || font.AssetURL == null)
            return;
        bool failed = font.LoadState == AssetLoadState.Failed ||
                      (font.LoadState == AssetLoadState.FullyLoaded && !font.IsValid);
        if (!failed && font.LoadState != AssetLoadState.FullyLoaded)
            return;
        lock (_gate)
        {
            if (!_byPath.TryGetValue(Normal(font.AssetURL.LocalPath), out var face) || face.Ready || face.Failed)
                return;
            face.Asset = font;
            face.Failed = failed;
            face.Ready = !failed;
        }
        Interlocked.Increment(ref _generation);
        if (failed)
            Lumora.Core.Logging.Logger.Warn($"SystemFontFallback: '{font.AssetURL.LocalPath}' did not load ({font.LoadFailureReason})");
    }

    private static bool Has(Face face, int codepoint)
        => face.Asset?.Hook is FontAssetHook hook && hook.HasGlyph(codepoint);

    private static string Normal(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return path;
        }
    }

    // the systems own pick for this text, queried with a family and language that suit the script so japanese kanji
    // come from a japanese face
    // only files with outlines, a colour bitmap font like most emoji fonts off windows cant become a distance field -xlinka
    private static string? Lookup(int codepoint, Script script)
    {
        string text = char.ConvertFromUtf32(codepoint);
        foreach (var (family, locale) in Hints(script))
        {
            string[] paths;
            try
            {
                paths = OS.GetSystemFontPathForText(family, text, locale);
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var path in paths)
                if (Usable(path))
                    return path;
        }
        return null;
    }

    // han characters draw the japanese way unless the game language is chinese, avatars carry japanese names way more
    // often than chinese ones and one character can look different in each -xlinka
    private static (string Family, string Locale)[] Hints(Script script)
    {
        string os = OS.GetName();
        string ui = Lumora.Core.Localization.LocaleManager.CurrentLocale ?? "";
        bool chinese = ui.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        bool traditional = chinese && (ui.Contains("TW", StringComparison.OrdinalIgnoreCase) || ui.Contains("HK", StringComparison.OrdinalIgnoreCase)
            || ui.Contains("Hant", StringComparison.OrdinalIgnoreCase));
        string zh = traditional ? "zh-TW" : "zh-CN";
        if (chinese && script == Script.Cjk)
            return os switch
            {
                "Windows" => new[] { (traditional ? "Microsoft JhengHei UI" : "Microsoft YaHei UI", zh), ("Yu Gothic UI", "ja") },
                "macOS" => new[] { (traditional ? "PingFang TC" : "PingFang SC", zh) },
                "Android" => new[] { ("sans-serif", zh) },
                _ => new[] { (traditional ? "Noto Sans CJK TC" : "Noto Sans CJK SC", zh), ("sans-serif", zh) },
            };
        if (os == "Windows")
            return script switch
            {
                Script.Cjk => new[] { ("Yu Gothic UI", "ja"), ("Meiryo", "ja"), ("MS Gothic", "ja") },
                Script.Hangul => new[] { ("Malgun Gothic", "ko") },
                Script.Thai => new[] { ("Leelawadee UI", "th") },
                Script.Indic => new[] { ("Nirmala UI", "") },
                Script.Emoji => new[] { ("Segoe UI Emoji", ""), ("Segoe UI Symbol", "") },
                _ => new[] { ("Segoe UI", ""), ("Segoe UI Symbol", "") },
            };
        if (os == "macOS")
            return script switch
            {
                Script.Cjk => new[] { ("Hiragino Sans", "ja") },
                Script.Hangul => new[] { ("Apple SD Gothic Neo", "ko") },
                _ => new[] { ("Helvetica Neue", "") },
            };
        if (os == "Android")
            return script switch
            {
                Script.Cjk => new[] { ("sans-serif", "ja") },
                Script.Hangul => new[] { ("sans-serif", "ko") },
                Script.Thai => new[] { ("sans-serif", "th") },
                _ => new[] { ("sans-serif", "") },
            };
        return script switch
        {
            Script.Cjk => new[] { ("Noto Sans CJK JP", "ja"), ("sans-serif", "ja") },
            Script.Hangul => new[] { ("Noto Sans CJK KR", "ko"), ("sans-serif", "ko") },
            Script.Thai => new[] { ("Noto Sans Thai", "th"), ("sans-serif", "th") },
            Script.Emoji => new[] { ("Noto Emoji", ""), ("sans-serif", "") },
            _ => new[] { ("sans-serif", "") },
        };
    }

    private static Script ScriptOf(int cp) => cp switch
    {
        >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F or >= 0xA960 and <= 0xA97F
            or >= 0xAC00 and <= 0xD7FF => Script.Hangul,
        >= 0x2E80 and <= 0x2FDF or >= 0x3000 and <= 0x312F or >= 0x3190 and <= 0x33FF or >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F
            or >= 0xFF00 and <= 0xFFEF or >= 0x1AFF0 and <= 0x1B16F or >= 0x20000 and <= 0x3FFFF => Script.Cjk,
        >= 0x0E00 and <= 0x0EFF => Script.Thai,
        >= 0x0900 and <= 0x0DFF => Script.Indic,
        >= 0x2600 and <= 0x27BF or >= 0x1F000 and <= 0x1FAFF => Script.Emoji,
        _ => Script.Other,
    };

    private static bool Usable(string path)
        => !string.IsNullOrEmpty(path) && File.Exists(path) && SfntTables.HasOutlines(path);
}
