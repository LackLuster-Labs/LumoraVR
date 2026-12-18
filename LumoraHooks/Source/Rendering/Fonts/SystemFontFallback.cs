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
using Lumora.Core.Localization;

namespace Lumora.Godot.Hooks;

// the machines fonts behind the games own, FontPicker says which. shared assets load on workers and stay for the session
// main thread except system lookups and load callbacks - xlinka
internal sealed class SystemFontFallback : IFontFallbackSource, IAssetRequester
{
    public static readonly SystemFontFallback Instance = new();

    private sealed class Face
    {
        public required string Path;
        public int Index;
        public FontAsset? Asset;
        public volatile bool Ready;
        public volatile bool Failed;
    }

    private readonly object _gate = new();
    private readonly List<Face> _faces = new();
    // by file and place in the file, a collection can be loaded as more than one of its faces
    private readonly Dictionary<string, Face> _byFile = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private volatile FontFallback.Selection _selection = FontFallback.Selected;
    // codepoint -> the face that draws it, null = nothing on this machine does
    private readonly ConcurrentDictionary<int, Face?> _answers = new();
    // codepoint -> the face it waits on while that loads
    private readonly Dictionary<int, Face> _waiting = new();
    private readonly Dictionary<FontScript, Face> _loading = new();
    // the faces picked for each script in the order they were. a script only ever draws from its own, whatever another
    // one loaded first and happens to have the character too
    private readonly Dictionary<FontScript, List<Face>> _picked = new();
    // codepoints whose system lookup hasn't come back yet, and the scripts being looked up
    private readonly HashSet<int> _asking = new();
    private readonly HashSet<FontScript> _lookingUp = new();
    private volatile HanForm _form = FontPicker.FormOf(LocaleManager.CurrentLocale);
    private AssetManager? _manager;
    private int _generation;

    private SystemFontFallback() => LocaleManager.Changed += FollowLanguage;

    private void FollowLanguage()
    {
        var form = FontPicker.FormOf(LocaleManager.CurrentLocale);
        if (form == _form)
            return;
        _form = form;
        FontFallback.Reselect();
    }

    public int Generation => Volatile.Read(ref _generation);

    public bool SupportsFile(string path) => Usable(path);

    private volatile InstalledFonts.Listing? _installed;
    private int _listing;

    // the lists the settings offer, read once on a worker the first time theyre asked for. empty until then, the settings
    // row fills in when they land - xlinka
    public IReadOnlyList<string> InstalledFamilies(bool cjk)
    {
        if (_installed is { } listed)
            return cjk ? listed.Cjk : listed.All;
        if (Interlocked.Exchange(ref _listing, 1) == 0)
            Task.Run(ListInstalled);
        return Array.Empty<string>();
    }

    public string? FileOf(string family)
        => _installed is { } listed && listed.Files.TryGetValue(family, out var file) ? file : null;

    private static void ListInstalledInto(List<(string Family, string Path)> found)
    {
        lock (LookupGate)
        {
            foreach (var family in OS.GetSystemFonts())
            {
                if (Machine.PathOf(family) is { } path)
                    found.Add((family, path));
            }
        }
    }

    private void ListInstalled()
    {
        var found = new List<(string Family, string Path)>();
        try
        {
            ListInstalledInto(found);
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"SystemFontFallback: could not list the installed fonts ({ex.Message})");
        }
        _installed = InstalledFonts.Sort(found);
    }

    public FontAsset? CachedFontFor(int codepoint) =>
        ReferenceEquals(_selection, FontFallback.Selected) && _answers.TryGetValue(codepoint, out var face)
            && face is { Ready: true } ? face.Asset : null;

    // a file this fallback loads, its hook skips the Latin warm-up since nothing draws Latin from it
    public static bool IsFace(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        string file = Normal(path);
        lock (Instance._gate)
            foreach (var face in Instance._faces)
                if (Same(face.Path, file))
                    return true;
        return false;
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

            var script = FontPicker.ScriptOf(codepoint);
            Face? preferred = script is FontScript.Cjk or FontScript.Hangul
                ? Preferred(selection.Cjk, codepoint, script, manager) : null;
            preferred ??= Preferred(selection.General, codepoint, script, manager);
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

            if (_picked.TryGetValue(script, out var picked))
            {
                foreach (var face in picked)
                {
                    if (face.Ready && Has(face, codepoint))
                    {
                        _answers[codepoint] = face;
                        _waiting.Remove(codepoint);
                        return face.Asset;
                    }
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

    // which face of a chosen collection file suits a script, by file and script. cleared with the answers
    private readonly Dictionary<(string Path, FontScript Script), int> _chosenFace = new();

    // Reserve the path before RequestAsset, which can call back synchronously.
    private Face? Preferred(string path, int codepoint, FontScript script, AssetManager manager)
    {
        if (path.Length == 0)
            return null;
        if (!_chosenFace.TryGetValue((path, script), out int index))
            _chosenFace[(path, script)] = index = FontPicker.Pick(codepoint, script, _form, new OneFile(path))?.Index ?? 0;
        string key = Key(path, index);
        if (!_byFile.TryGetValue(key, out var face))
        {
            face = new Face { Path = Normal(path), Index = index };
            _byFile.Add(key, face);
            _faces.Add(face);
            Task.Run(() => Load(manager, face));
        }
        return face.Failed || (face.Ready && !Has(face, codepoint)) ? null : face;
    }

    private void Load(AssetManager manager, Face face)
    {
        try
        {
            if (!Usable(face.Path))
                throw new InvalidDataException("Missing font or unsupported outlines");
            manager.RequestAsset<FontAsset>(new Uri(face.Path), this, FontFaceVariant.For(face.Index));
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

    private void Resolve(int codepoint, FontScript script, AssetManager manager, FontFallback.Selection selection)
    {
        FontFace? found = null;
        try
        {
            lock (LookupGate)
                found = FontPicker.Pick(codepoint, script, _form, Machine);
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"SystemFontFallback: looking up U+{codepoint:X4} failed: {ex.Message}");
        }
        Face? load = null;
        lock (_gate)
        {
            if (!ReferenceEquals(manager, _manager) || !ReferenceEquals(selection, _selection))
                return;
            _lookingUp.Remove(script);
            _asking.RemoveWhere(cp => FontPicker.ScriptOf(cp) == script);
            if (found == null)
                _answers[codepoint] = null;
            else if (_byFile.TryGetValue(Key(found.Path, found.Index), out var known))
            {
                Picked(script, known);
                if (!known.Ready && !known.Failed)
                {
                    _loading[script] = known;
                    _waiting[codepoint] = known;
                }
                else if (!known.Ready || !Has(known, codepoint))
                    _answers[codepoint] = null;
            }
            else
            {
                load = new Face { Path = Normal(found.Path), Index = found.Index };
                _faces.Add(load);
                _byFile[Key(found.Path, found.Index)] = load;
                Picked(script, load);
                _loading[script] = load;
                _waiting[codepoint] = load;
            }
        }
        if (load != null)
        {
            Lumora.Core.Logging.Logger.Log($"SystemFontFallback: U+{codepoint:X4} ({script}, {_form} forms) draws from '{found!.Family}' in '{found.Path}'");
            Load(manager, load);
        }
        Interlocked.Increment(ref _generation);
    }

    // call with _gate held
    private void Picked(FontScript script, Face face)
    {
        if (!_picked.TryGetValue(script, out var faces))
            _picked[script] = faces = new List<Face>();
        if (!faces.Contains(face))
            faces.Add(face);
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
        _byFile.Clear();
        ClearAnswers();
    }

    private void ClearAnswers()
    {
        _answers.Clear();
        _waiting.Clear();
        _loading.Clear();
        _asking.Clear();
        _lookingUp.Clear();
        _picked.Clear();
        _chosenFace.Clear();
    }

    void IAssetRequester.AssignAsset(Asset asset)
    {
        if (asset is not FontAsset font || font.AssetURL == null)
            return;
        lock (_gate)
            if (_byFile.TryGetValue(Key(font.AssetURL.LocalPath, FontFaceVariant.IndexOf(font)), out var face))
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
            if (!_byFile.TryGetValue(Key(font.AssetURL.LocalPath, FontFaceVariant.IndexOf(font)), out var face) || face.Ready || face.Failed)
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

    private static string Key(string path, int index) => $"{Normal(path)}|{index}";

    private static bool Same(string a, string b)
        => string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // only files with outlines, a colour bitmap font like most emoji fonts off windows cant become a distance field -xlinka
    private static bool Usable(string path)
        => !string.IsNullOrEmpty(path) && File.Exists(path) && SfntTables.HasOutlines(path);

    private static readonly IFontSource Machine = new MachineFonts();

    // what the os says is installed, under LookupGate
    private sealed class MachineFonts : IFontSource
    {
        private readonly Dictionary<string, IReadOnlyList<FontFace>> _read = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _paths = new(StringComparer.Ordinal);
        private List<string>? _all;

        public string? PathOf(string family)
        {
            if (!_paths.TryGetValue(family, out var path))
            {
                path = OS.GetSystemFontPath(family);
                _paths[family] = path = string.IsNullOrEmpty(path) ? null : path;
            }
            return path;
        }

        public IEnumerable<string> Matches(string family, string text, string locale)
            => OS.GetSystemFontPathForText(family, text, locale);

        // once a session, a few hundred lookups on this worker
        public IEnumerable<string> All()
        {
            if (_all != null)
                return _all;
            var all = new List<string>();
            foreach (var family in OS.GetSystemFonts())
                if (PathOf(family) is { } path)
                    all.Add(path);
            return _all = all;
        }

        public IEnumerable<string> Siblings(string path) => Beside(path);

        public IReadOnlyList<FontFace> Faces(string path)
        {
            if (!_read.TryGetValue(path, out var faces))
                _read[path] = faces = SfntTables.Faces(path);
            return faces;
        }

        public bool Covers(FontFace face, int codepoint) => SfntTables.Covers(face.Path, face.Index, codepoint);
    }

    // a hand picked font file, only which of its faces to use is still open
    private sealed class OneFile : IFontSource
    {
        private readonly string _path;

        public OneFile(string path) => _path = path;

        public string? PathOf(string family) => null;
        public IEnumerable<string> Matches(string family, string text, string locale) => new[] { _path };
        public IEnumerable<string> All() => Array.Empty<string>();
        public IEnumerable<string> Siblings(string path) => Array.Empty<string>();
        public IReadOnlyList<FontFace> Faces(string path) => SfntTables.Faces(path);
        public bool Covers(FontFace face, int codepoint) => SfntTables.Covers(face.Path, face.Index, codepoint);
    }

    // NotoSansCJK-Black.ttc sits next to NotoSansCJK-Regular.ttc
    private static IEnumerable<string> Beside(string path)
    {
        string? folder = System.IO.Path.GetDirectoryName(path);
        string name = System.IO.Path.GetFileNameWithoutExtension(path);
        int dash = name.LastIndexOf('-');
        if (folder == null || dash <= 0)
            return Array.Empty<string>();
        try
        {
            return Directory.GetFiles(folder, name[..dash] + "-*" + System.IO.Path.GetExtension(path));
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }
}
