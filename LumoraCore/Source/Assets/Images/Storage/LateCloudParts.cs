// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

// a missing cloud part may arrive after the owners next save or repair - xlinka
internal static class LateCloudParts
{
    private const double LookEverySeconds = 0.5;

    // a part thats here and still fails to load is broken not late. few retries then the failure stands
    private const int MostReloads = 3;

    private sealed class Watch
    {
        public readonly string Hash;
        public readonly HashSet<AssetID> Ids = new();
        public readonly long Since = Stopwatch.GetTimestamp();
        public volatile bool Arrived;
        public bool CheckHere = true;
        public bool AskedWearer;
        public int Touched;
        public Task? Read;
        public int Reads;
        public long NextRead;
        public AssetReload.Landed? Reload;
        public int Reloads;

        public Watch(string hash) => Hash = hash;
    }

    private static readonly Dictionary<string, Watch> _watches = new(StringComparer.Ordinal);
    private static readonly List<Watch> _looking = new();
    private static readonly List<AssetID> _ids = new();
    private static readonly List<IAssetRequester> _holders = new();
    private static readonly List<IAssetReload> _reloading = new();
    private static readonly Action<string> _onContentReady = OnContentReady;
    private static ContentCache? _heard;
    private static int _count;
    private static long _nextLook;

    // kept only for a cloud blob not on this machine, service doesnt have it or cant be reached
    // local bytes that fail are broken not late
    internal static void Failed(LoadableAsset asset)
    {
        var url = asset.AssetURL;
        var hash = ContentCache.ContentHashOf(url);
        var cache = Engine.Current?.ContentCache;
        if (url == null || hash == null || cache == null)
            return;
        if (!cache.IsMissing(hash) && (cache.Contains(hash) || Engine.Current?.LocalDB?.UriForHash(hash) != null))
            return;
        lock (_watches)
        {
            if (!_watches.TryGetValue(hash, out var watch))
            {
                _watches[hash] = watch = new Watch(hash);
                Volatile.Write(ref _count, _watches.Count);
            }
            watch.Ids.Add(new AssetID(url, asset.GetType()));
            watch.Touched++;
        }
    }

    internal static void Tick(AssetManager manager)
    {
        if (Volatile.Read(ref _count) == 0)
            return;
        long now = Stopwatch.GetTimestamp();
        if (now < _nextLook)
            return;
        _nextLook = now + (long)(LookEverySeconds * Stopwatch.Frequency);
        var cache = manager.Engine?.ContentCache;
        if (cache == null)
            return;
        if (!ReferenceEquals(cache, _heard))
        {
            if (_heard != null)
                _heard.ContentReady -= _onContentReady;
            cache.ContentReady += _onContentReady;
            _heard = cache;
        }

        _looking.Clear();
        lock (_watches)
            _looking.AddRange(_watches.Values);
        foreach (var watch in _looking)
        {
            bool keep;
            int touched;
            lock (_watches)
                touched = watch.Touched;
            try
            {
                keep = Look(watch, manager, cache);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"LateCloudParts: {Short(watch.Hash)}: {ex.Message}");
                keep = false;
            }
            if (keep)
                continue;
            // skip if a load failed on it again meanwhile, that holder came after the check
            lock (_watches)
            {
                if (watch.Touched != touched)
                    continue;
                _watches.Remove(watch.Hash);
                Volatile.Write(ref _count, _watches.Count);
            }
        }
        _looking.Clear();
    }

    // false once the watch is over
    private static bool Look(Watch watch, AssetManager manager, ContentCache cache)
    {
        if (watch.Reload != null)
        {
            watch.Reload.Pump();
            if (watch.Reload.Finished)
                watch.Reload = null;
            return true;
        }

        _ids.Clear();
        lock (_watches)
            _ids.AddRange(watch.Ids);
        _holders.Clear();
        foreach (var id in _ids)
            manager.CollectFailed(id, _holders);
        if (_holders.Count == 0)
        {
            if (!watch.Arrived)
                LumoraLogger.Debug($"LateCloudParts: nothing asks for {Short(watch.Hash)} any more after {watch.Reads} read(s); no longer waiting for it");
            return false;
        }

        if (watch.Read is { IsCompleted: true })
        {
            watch.Read = null;
            watch.CheckHere = true;
            watch.NextRead = Stopwatch.GetTimestamp() + (long)(ContentCache.WaitAfter(watch.Reads).TotalSeconds * Stopwatch.Frequency);
        }
        if (!watch.Arrived && watch.CheckHere)
        {
            watch.CheckHere = false;
            if (cache.Contains(watch.Hash))
                watch.Arrived = true;
        }

        if (watch.Arrived)
        {
            if (watch.Reloads >= MostReloads)
                return false;
            _reloading.Clear();
            foreach (var holder in _holders)
            {
                if (holder is IAssetReload provider && !_reloading.Contains(provider))
                    _reloading.Add(provider);
            }
            if (_reloading.Count == 0)
                return false;
            watch.Reloads++;
            watch.Reload = new AssetReload.Landed(_ids[0].Url, _reloading);
            LumoraLogger.Debug($"LateCloudParts: {Short(watch.Hash)} is here {Stopwatch.GetElapsedTime(watch.Since).TotalSeconds:0.0} s after it failed "
                + $"({watch.Reads} read(s) since); loading it again for {watch.Reload.Providers} provider(s) in {watch.Reload.Worlds} world(s)");
            _reloading.Clear();
            return true;
        }

        if (!Wanted(_holders))
            return true;
        if (!watch.AskedWearer)
            watch.AskedWearer = AskWearer(watch, _holders);
        if (watch.Read != null || cache.IsMissing(watch.Hash) || !Connectivity.IsOnline || Stopwatch.GetTimestamp() < watch.NextRead)
            return true;
        watch.Read = cache.Prefetch(watch.Hash);
        watch.Reads++;
        return true;
    }

    // ASKING THE WEARER
    // only kept if the bytes hash to the name, a peer can send any old shit, filed by that hash -xlinka
    private static bool AskWearer(Watch watch, List<IAssetRequester> holders)
    {
        foreach (var holder in holders)
        {
            if (holder is not Component { IsDestroyed: false } component)
                continue;
            var user = component.Slot?.ActiveUser ?? BroughtBy(component);
            var transferer = component.World?.Session?.AssetTransferer;
            var machine = user?.MachineID?.Value;
            if (user == null || user.IsLocal || transferer == null || string.IsNullOrEmpty(machine))
                continue;
            var address = $"local://{machine}/{watch.Hash}";
            LumoraLogger.Debug($"LateCloudParts: {Short(watch.Hash)} is not on the service; asking {user.UserName?.Value} for it");
            transferer.RequestAsset(new Uri(address), (_, path) => FromWearer(watch, address, path));
            return true;
        }
        return false;
    }

    private static User? BroughtBy(Component component)
    {
        byte owner = component.ReferenceID.GetUserByte();
        if (!RefIDConstants.IsValidUserByte(owner) || component.World is not { } world)
            return null;
        foreach (var user in world.GetAllUsers())
        {
            if (user.HoldsByte(owner))
                return user;
        }
        return null;
    }

    // runs on the session thread, the check reads the whole file so it moves off it
    private static void FromWearer(Watch watch, string address, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            LumoraLogger.Debug($"LateCloudParts: the wearer does not have {Short(watch.Hash)} either");
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                // transfer already filed it, the file is sealed so hash it through the store
                string hash;
                using (var stream = Engine.Current?.LocalDB?.OpenRead(address) ?? AssetFiles.Open(path))
                    hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                if (hash != watch.Hash)
                {
                    LumoraLogger.Warn($"LateCloudParts: what the wearer sent for {Short(watch.Hash)} is not that part; not kept");
                    if (Engine.Current?.LocalDB is { } db)
                        _ = db.DeleteAssetAsync(address);
                    else
                        File.Delete(path);
                    return;
                }
                if (Engine.Current?.LocalDB?.AdoptGatheredAsset(address, path) == null)
                    return;
                watch.Arrived = true;
                LumoraLogger.Debug($"LateCloudParts: {Short(watch.Hash)} came from its wearer");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LumoraLogger.Warn($"LateCloudParts: could not keep {Short(watch.Hash)} from its wearer: {ex.Message}");
            }
        });
    }

    // true if something draws with it or points at it, unreferenced holders arent worth a request
    // the watch stays so a returning reference restarts the reads
    private static bool Wanted(List<IAssetRequester> holders)
    {
        foreach (var holder in holders)
        {
            if (holder is IAssetProvider { AssetReferenceCount: > 0 } && holder is Component { IsDestroyed: false })
                return true;
        }
        return false;
    }

    private static void OnContentReady(string key)
    {
        lock (_watches)
        {
            if (_watches.TryGetValue(key, out var watch))
                watch.Arrived = true;
        }
    }

    private static string Short(string hash) => hash.Length > 12 ? hash.Substring(0, 12) : hash;
}
