// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Assets;

// Font files share deduplicated FontAssets; loaded files are merged into one FontSet.
[ComponentCategory("Assets")]
public sealed class FontProvider : AssetProvider<FontSet>, IAssetRequester, IUrlAssetProvider
{
    public readonly Sync<Uri> URL;
    public readonly SyncFieldList<Uri> FallbackURLs;

    private readonly FontSet _fontSet = new();
    private readonly object _lock = new();
    private readonly List<Uri> _requested = new();           // resolved file URLs, in render order
    private readonly Dictionary<Uri, FontAsset> _loaded = new();
    private readonly HashSet<string> _fetched = new();
    private bool _setInitialized;
    private Uri? _namedFile;
    private Uri? _failedAddress;
    private string? _failure;

    public FontProvider()
    {
        URL = new Sync<Uri>(this, null!);
        FallbackURLs = new SyncFieldList<Uri>();
    }

    public override FontSet Asset => _fontSet.IsValid ? _fontSet : null!;
    public override bool IsAssetAvailable => _fontSet.IsValid;

    // primary, else the first fallback
    public Uri? SourceUrl => URL.Value ?? (FallbackURLs.Count > 0 ? FallbackURLs[0] : null);

    public bool IsLoadPending => SourceUrl != null && !IsAssetAvailable && LoadFailure == null;

    // Keep the file error visible when the only usable fonts are local machine fallbacks.
    public string? LoadFailure
    {
        get
        {
            if (_fontSet.Fonts.Count != 0)
                return null;
            var named = SourceUrl;
            lock (_lock)
                return named != null && named == _failedAddress ? _failure : null;
        }
    }

    // only the named file's failure is reported, a fallback failing changes nothing
    private void Failed(Uri address, string why)
    {
        if (address != SourceUrl)
            return;
        lock (_lock)
        {
            _failedAddress = address;
            _failure = why;
        }
    }

    protected override void UpdateAsset()
    {
        if (!_setInitialized)
        {
            _fontSet.InitializeDynamic();
            _fontSet.SetOwner(this);
            _setInitialized = true;
        }

        var manager = Engine.Current?.AssetManager;
        if (manager == null)
            return;

        var named = SourceUrl;
        var namedFile = named != null ? ProcessURL(named) : null;
        lock (_lock)
            _namedFile = namedFile;

        // primary first, then fallbacks, deduped
        var desired = new List<Uri>();
        AddResolved(desired, URL.Value);
        foreach (var fallback in FallbackURLs)
            AddResolved(desired, fallback);

        List<Uri> toRelease, toRequest;
        lock (_lock)
        {
            toRelease = _requested.Where(u => !desired.Contains(u)).ToList();
            toRequest = desired.Where(u => !_requested.Contains(u)).ToList();
            _requested.Clear();
            _requested.AddRange(desired);
            foreach (var u in toRelease)
                _loaded.Remove(u);
        }

        // request/release outside the lock, RequestAsset can call back into AssignAsset
        foreach (var u in toRelease)
            manager.ReleaseAsset<FontAsset>(u, this);
        foreach (var u in toRequest)
            manager.RequestAsset<FontAsset>(u, this);

        RebuildFontSet();
    }

    protected override void FreeAsset()
    {
        var manager = Engine.Current?.AssetManager;
        List<Uri> toRelease;
        lock (_lock)
        {
            toRelease = new List<Uri>(_requested);
            _requested.Clear();
            _loaded.Clear();
            _failedAddress = null;
            _failure = null;
        }
        foreach (var u in toRelease)
            manager?.ReleaseAsset<FontAsset>(u, this);

        _fontSet.SetFonts(Array.Empty<FontAsset>());
        AssetRemoved();
    }

    void IAssetRequester.AssignAsset(Asset asset)
    {
        var font = (FontAsset)asset;
        lock (_lock)
        {
            _loaded[font.AssetURL] = font;
        }
    }

    void IAssetRequester.AssetLoadStateUpdated(Asset asset)
    {
        // loads finish on their own threads
        Uri? file;
        lock (_lock)
            file = _namedFile;
        if ((asset.LoadState == AssetLoadState.Failed ||
             (asset.LoadState == AssetLoadState.FullyLoaded && asset is FontAsset { IsValid: false }))
            && asset.AssetURL == file && SourceUrl is { } named)
            Failed(named, asset.LoadFailureReason ?? $"could not load {named}");
        RebuildFontSet();
    }

    // only a resolved file goes in the set. a local:// address with no file here is another users import
    // and mustnt be skipped for good or that packages fonts stay missing on this machine and the text draws fuck all -xlinka
    private void AddResolved(List<Uri> into, Uri raw)
    {
        if (raw == null)
            return;
        var resolved = ProcessURL(raw);
        if (resolved == null)
        {
            Failed(raw, $"could not find {raw}");
            return;
        }
        bool local = string.Equals(resolved.Scheme, "local", StringComparison.OrdinalIgnoreCase);
        if (resolved.IsFile || (local && Engine.Current?.LocalDB?.Exists(resolved.OriginalString) == true))
        {
            if (!into.Contains(resolved))
                into.Add(resolved);
            return;
        }
        if (local)
            FetchFromSession(raw, resolved.OriginalString);
        else
            Failed(raw, $"a font loads from a file or a local address, not {resolved.Scheme}");
    }

    private void FetchFromSession(Uri raw, string uri)
    {
        lock (_lock)
        {
            if (!_fetched.Add(uri))
                return;
        }

        var world = World;
        _ = Lumora.Core.Networking.AssetFetcher.EnsureLocalAsync(uri).ContinueWith(task =>
        {
            if (world == null || world.IsDisposed)
                return;
            world.RunSynchronously(() =>
            {
                if (IsDestroyed || AssetReferenceCount <= 0)
                    return;
                if (task.IsCompletedSuccessfully && task.Result)
                    UpdateAsset();
                else
                {
                    Failed(raw, $"No font data arrived for {uri}");
                    RebuildFontSet();
                }
            });
        }, System.Threading.Tasks.TaskScheduler.Default);
    }

    private void RebuildFontSet()
    {
        // loads complete on their own threads so build AND apply under the lock or a slower thread publishes older
        // membership last -xlinka
        var fonts = new List<FontAsset>();
        lock (_lock)
        {
            foreach (var u in _requested)
            {
                if (_loaded.TryGetValue(u, out var font) &&
                    font.IsValid && font.LoadState is AssetLoadState.PartiallyLoaded or AssetLoadState.FullyLoaded)
                {
                    fonts.Add(font);
                }
            }

            bool failed = fonts.Count == 0 && _failedAddress != null && _failedAddress == SourceUrl;
            _fontSet.SetFonts(fonts, useFallbackOnly: failed);
        }

        if (_fontSet.IsValid)
        {
            AssetCreated();
            AssetUpdated();
        }
    }
}
