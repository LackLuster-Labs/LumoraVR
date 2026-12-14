// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.UI.Worlds;

// gated on a content hash, discovery re-reports every listed session about once a second
// a new hash must destroy the old provider or the dash grows one live bloody component per poll -xlinka
internal sealed class ThumbnailCache
{
    private sealed class Entry
    {
        public string Hash = string.Empty;
        public ImageProvider? Provider;
        public bool Loading;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Slot _host;
    private readonly Worker _owner;

    // providers live on their own host slot so clearing is one DestroyChildren and no asset component sits in the
    // middle of the browsers layout
    public ThumbnailCache(Worker owner, Slot host)
    {
        _owner = owner;
        _host = host;
    }

    public ImageProvider? Get(string key)
    {
        if (_entries.TryGetValue(key, out var entry) && entry.Provider != null && !entry.Provider.IsDestroyed)
            return entry.Provider;
        return null;
    }

    // live session's inline picture. onReady fires on the world thread once a NEW picture is resident
    public void OfferBase64(string key, string? base64, Action? onReady)
    {
        if (string.IsNullOrEmpty(base64))
            return;
        // the base64 IS the content, so hash it directly, cheaper than decoding
        Offer(key, base64!.Length.ToString() + ":" + base64.GetHashCode().ToString("x8"),
            () => Task.FromResult<byte[]?>(DecodeBase64(base64!)), onReady);
    }

    // saved world sidecar, keyed on size + write time so an unchanged file is never re-read
    public void OfferFile(string key, string path, Action? onReady)
    {
        long length;
        long ticks;
        try
        {
            var info = new System.IO.FileInfo(path);
            if (!info.Exists)
                return;
            length = info.Length;
            ticks = info.LastWriteTimeUtc.Ticks;
        }
        catch
        {
            return;
        }
        Offer(key, length.ToString() + ":" + ticks.ToString(), async () =>
        {
            try
            {
                return await AssetFiles.ReadAllBytesAsync(path).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }, onReady);
    }

    public void Forget(string key)
    {
        if (!_entries.TryGetValue(key, out var entry))
            return;
        _entries.Remove(key);
        Destroy(entry.Provider);
    }

    // content service picture by hash, the provider streams it like any cloud asset
    public void OfferHash(string key, string? hash)
    {
        if (string.IsNullOrEmpty(hash))
            return;
        string mark = "hash:" + hash;
        if (_entries.TryGetValue(key, out var existing) && existing.Hash == mark)
            return;
        var provider = _host.AddSlot("Thumb").AttachComponent<ImageProvider>();
        provider.URL.Value = new Uri("lumora:///" + hash);
        provider.GenerateMipmaps.Value = false;
        provider.MaxSizeOverride.Value = -1;
        _entries[key] = new Entry { Hash = mark, Provider = provider };
        Destroy(existing?.Provider);
    }

    public void OfferUrl(string key, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return;
        string hash = "url:" + uri.AbsoluteUri;
        if (_entries.TryGetValue(key, out var existing) && (existing.Hash == hash || existing.Loading))
            return;
        var provider = _host.AddSlot("Thumb").AttachComponent<ImageProvider>();
        provider.URL.Value = uri;
        provider.GenerateMipmaps.Value = false;
        provider.MaxSizeOverride.Value = -1;
        _entries[key] = new Entry { Hash = hash, Provider = provider };
        Destroy(existing?.Provider);
    }

    public void Clear()
    {
        foreach (var entry in _entries.Values)
            Destroy(entry.Provider);
        _entries.Clear();
    }

    private void Offer(string key, string hash, Func<Task<byte[]?>> load, Action? onReady)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            entry = new Entry();
            _entries[key] = entry;
        }
        if (entry.Loading || string.Equals(entry.Hash, hash, StringComparison.Ordinal))
            return;

        entry.Loading = true;
        // decode and disk write in the background, URL write and swap back on the world thread since ImageProvider is
        // a datamodel component
        _owner.StartTask(async () =>
        {
            string? url = null;
            try
            {
                await WorldContext.ToBackground();
                var bytes = await load().ConfigureAwait(false);
                var db = Engine.Current?.LocalDB;
                if (bytes != null && bytes.Length > 0 && db != null)
                    url = await db.SaveAssetAsync(bytes, ".jpg").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"WorldsScreen: couldn't prepare a thumbnail: {ex.Message}");
            }

            await WorldContext.ToWorld();
            entry.Loading = false;
            if (_host == null || _host.IsDestroyed || string.IsNullOrEmpty(url))
                return;
            if (!_entries.TryGetValue(key, out var live) || !ReferenceEquals(live, entry))
                return;   // key forgotten or cache cleared while loading

            var replaced = entry.Provider;
            var provider = _host.AddSlot("Thumb").AttachComponent<ImageProvider>();
            provider.URL.Value = new Uri(url!);
            // card art is small and never seen at an angle, so no mips. the texture cap doesn't matter for a 256x144 picture
            provider.GenerateMipmaps.Value = false;
            provider.MaxSizeOverride.Value = -1;
            entry.Provider = provider;
            entry.Hash = hash;
            Destroy(replaced);
            onReady?.Invoke();
        });
    }

    private static void Destroy(ImageProvider? provider)
    {
        if (provider == null || provider.IsDestroyed)
            return;
        // one provider per slot, destroy the slot too or empty children pile up
        provider.Slot?.Destroy();
    }

    private static byte[]? DecodeBase64(string base64)
    {
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;   // peer sent something that isn't base64
        }
    }
}
