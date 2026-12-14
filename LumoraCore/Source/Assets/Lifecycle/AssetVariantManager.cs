// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// one per (URL, type). equal variant descriptors share an instance, exact match only, nothing here generates variants
public abstract class AssetVariantManager
{
    public readonly Uri AssetURL;
    public readonly AssetManager AssetManager;

    // serializes variant add/remove and unload scheduling
    internal readonly object VariantLock = new();

    public Engine Engine => AssetManager.Engine;

    public abstract int RequestCount { get; }
    public abstract Type AssetType { get; }

    protected AssetVariantManager(Uri assetUrl, AssetManager manager)
    {
        AssetURL = assetUrl;
        AssetManager = manager;
    }

    // from is the address this requester knows the content by, the first one loads it and another gets tried if that fails
    public abstract void RequestAsset(IAssetRequester requester, IAssetVariantDescriptor? descriptor, Uri? from = null);
    public abstract void RemoveRequest(IAssetRequester requester, IAssetVariantDescriptor? descriptor);

    internal abstract void OnAssetUnloaded(LoadableAsset asset);

    internal abstract void OnAssetFailed(LoadableAsset asset);

    // loaded or partly loaded, so the address it came from is alive
    internal abstract void OnAssetAnswered(LoadableAsset asset);

    internal abstract bool Forget(IAssetVariantDescriptor? descriptor);

    internal abstract void CollectFailed(List<IAssetRequester> into);

    // unloads only if nothing references the asset when the delay ends
    // a later schedule bumps UnloadKey and wins, so a request + release in between can't cut the delay short
    internal void ScheduleUnload(LoadableAsset asset, float seconds)
    {
        asset.UnloadKey++;
        int key = asset.UnloadKey;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds)).ConfigureAwait(false);
                lock (VariantLock)
                {
                    if (asset.UnloadKey == key && asset.ActiveRequestCount <= 0)
                    {
                        asset.QueueUnload();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"AssetVariantManager: error scheduling unload for {AssetURL}: {ex.Message}");
            }
        });
    }
}

public sealed class AssetVariantManager<A> : AssetVariantManager where A : LoadableAsset, new()
{
    private static readonly object DefaultKey = new();

    private readonly Dictionary<object, A> _variants = new();

    // every address this content got requested under, plus per variant the ones already tried
    // one user leaving mid transfer must not fail everyone else wearing the same file under their own address -xlinka
    private readonly List<Uri> _addresses = new();
    private readonly Dictionary<object, HashSet<string>> _tried = new();

    // race another known address after AnswerSeconds without progress
    // the first completed transfer satisfies all waiters - xlinka
    internal static double AnswerSeconds = 8;

    private readonly Dictionary<object, A> _racers = new();
    private readonly Dictionary<object, long> _since = new();
    private readonly HashSet<object> _raceDue = new();

    private sealed class RaceHold : IAssetRequester
    {
        public static readonly RaceHold Instance = new();
        public void AssignAsset(Asset asset) { }
        public void AssetLoadStateUpdated(Asset asset) { }
    }

    private static bool Waiting(A asset) => asset.LoadState is AssetLoadState.Created or AssetLoadState.LoadStarted;

    // derived texture bytes are machine-specific and cannot be shared by base hash alone
    // converge on a shared local ladder only after rebuilding from the verified base - xlinka
    private static readonly bool SplitsByMachine = typeof(A) == typeof(TextureAsset);
    private bool _ownLadder;
    private bool _buildingOwn;

    private sealed record MachineKey(object Variant, string Machine);

    private static string MachineOf(Uri url)
    {
        var s = url.OriginalString;
        if (!s.StartsWith("local://", StringComparison.Ordinal))
            return string.Empty;
        int slash = s.IndexOf('/', 8);
        return slash > 8 ? s.Substring(8, slash - 8) : string.Empty;
    }

    // this machines address of the bytes, null when they have none, not local:// or a derived file
    private Uri? OwnAddress()
    {
        var db = AssetManager.Engine?.LocalDB;
        var content = AssetID.ContentOf(AssetURL);
        if (db == null || content == null || content.IndexOf('~') >= 0)
            return null;
        return new Uri($"local://{db.MachineId}/{content}");
    }

    private bool OwnLadderHere(Uri own)
    {
        var db = AssetManager.Engine?.LocalDB;
        return db != null && db.Exists(own.OriginalString) && TextureVariantStore.ListCachedVariants(db, own.OriginalString).Count > 0;
    }

    // under VariantLock
    private object KeyFor(IAssetVariantDescriptor? descriptor, Uri url, out Uri load)
    {
        object variant = descriptor ?? DefaultKey;
        load = url;
        if (!SplitsByMachine || OwnAddress() is not { } own)
            return variant;
        if (!_ownLadder && OwnLadderHere(own))
            _ownLadder = true;
        if (_ownLadder)
        {
            load = own;
            return variant;
        }
        return new MachineKey(variant, MachineOf(url));
    }

    // can this address stand in for the variant's, never another machine's for texture rungs
    private static bool Fits(object key, Uri address) => !SplitsByMachine || (key is MachineKey m && MachineOf(address) == m.Machine);

    // under VariantLock
    private void MaybeBuildOwn(IAssetVariantDescriptor? descriptor)
    {
        if (_buildingOwn || _ownLadder || OwnAddress() is not { } own)
            return;
        var machines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in _variants.Keys)
        {
            if (key is MachineKey m)
                machines.Add(m.Machine);
        }
        if (machines.Count < 2)
            return;
        _buildingOwn = true;
        var picture = descriptor as TextureVariantDescriptor;
        OwnLadders.Build(own, _addresses.ToArray(), picture?.IsNormalMap ?? false, picture?.GenerateMipmaps ?? true, OnOwnLadder);
    }

    private void OnOwnLadder(bool built)
    {
        lock (VariantLock)
        {
            _buildingOwn = false;
            if (!built || OwnAddress() is not { } own)
                return;
            _ownLadder = true;
            // shared one loads first and everyone moves once it's whole, so a texture never blanks on the way
            foreach (var group in _variants.Where(e => e.Key is MachineKey).ToList().GroupBy(e => ((MachineKey)e.Key).Variant))
            {
                if (!_variants.TryGetValue(group.Key, out var shared))
                    shared = Make(group.Key, group.First().Value.TargetVariant, own);
                _merging[shared] = group.Select(e => e.Key).ToList();
                shared.TryAddRequest(RaceHold.Instance);
                if (shared.LoadState == AssetLoadState.FullyLoaded)
                    MoveOnto(shared);
            }
        }
    }

    private readonly Dictionary<A, List<object>> _merging = new();

    // under VariantLock
    private void MoveOnto(A shared)
    {
        if (!_merging.Remove(shared, out var keys))
            return;
        int moved = 0;
        foreach (var key in keys)
        {
            if (!_variants.TryGetValue(key, out var from))
                continue;
            var requesters = new List<IAssetRequester>();
            from.CollectRequesters(requesters);
            foreach (var requester in requesters)
                from.RemoveRequest(requester);
            _variants.Remove(key);
            _tried.Remove(key);
            _since.Remove(key);
            DropRacer(key);
            ScheduleUnload(from, 0f);
            foreach (var requester in requesters)
                shared.TryAddRequest(requester);
            moved++;
        }
        shared.RemoveRequest(RaceHold.Instance);
        Logger.Log($"AssetVariantManager: {shared.AssetURL} is this machine's own ladder now, {moved} machine instance(s) moved onto it");
    }

    public override Type AssetType => typeof(A);

    public override int RequestCount
    {
        get
        {
            lock (VariantLock)
            {
                int count = 0;
                foreach (var variant in _variants.Values)
                    count += variant.ActiveRequestCount;
                return count;
            }
        }
    }

    public AssetVariantManager(Uri assetUrl, AssetManager manager)
        : base(assetUrl, manager)
    {
    }

    public override void RequestAsset(IAssetRequester requester, IAssetVariantDescriptor? descriptor, Uri? from = null)
    {
        var url = from ?? AssetURL;
        lock (VariantLock)
        {
            if (!_addresses.Exists(a => a.OriginalString == url.OriginalString))
                _addresses.Add(url);
            object key = KeyFor(descriptor, url, out var load);
            if (!_variants.TryGetValue(key, out var asset))
            {
                asset = Make(key, descriptor, load);
                if (key is MachineKey)
                    MaybeBuildOwn(descriptor);
            }
            else if (asset.LoadState == AssetLoadState.Failed && !Tried(key, url))
                asset = Replace(key, asset, url);
            else if (Waiting(asset) && !Tried(key, url))
                ScheduleRace(key, asset);
            asset.TryAddRequest(requester);
        }
    }

    // under VariantLock
    private void ScheduleRace(object key, A slow)
    {
        if (_racers.ContainsKey(key) || !_raceDue.Add(key))
            return;
        double waited = _since.TryGetValue(key, out long since)
            ? (System.Diagnostics.Stopwatch.GetTimestamp() - since) / (double)System.Diagnostics.Stopwatch.Frequency
            : 0;
        var delay = TimeSpan.FromSeconds(System.Math.Max(0, AnswerSeconds - waited));
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay).ConfigureAwait(false);
                lock (VariantLock)
                {
                    _raceDue.Remove(key);
                    if (_variants.TryGetValue(key, out var current) && ReferenceEquals(current, slow) && Waiting(slow)
                        && !_racers.ContainsKey(key))
                        StartRacer(key, slow);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"AssetVariantManager: asking another address for {AssetURL} failed: {ex.Message}");
            }
        });
    }

    // under VariantLock
    private void StartRacer(object key, A slow)
    {
        var other = _addresses.Find(a => !Tried(key, a) && Fits(key, a));
        if (other == null)
            return;
        var racer = new A { VariantManager = this, TargetVariant = slow.TargetVariant };
        racer.InitializeStatic(other, AssetManager);
        _tried[key].Add(other.OriginalString);
        _racers[key] = racer;
        Logger.Log($"AssetVariantManager: nothing from {slow.AssetURL} in {AnswerSeconds:0} s, asking {other} as well");
        racer.TryAddRequest(RaceHold.Instance);
    }

    // under VariantLock, everyone waiting on the variant moves to the one that came through
    private void Promote(object key, A from, A to)
    {
        var moving = new List<IAssetRequester>();
        from.CollectRequesters(moving);
        foreach (var requester in moving)
            from.RemoveRequest(requester);
        _variants[key] = to;
        _since[key] = System.Diagnostics.Stopwatch.GetTimestamp();
        ScheduleUnload(from, 0f);
        foreach (var requester in moving)
            to.TryAddRequest(requester);
        to.RemoveRequest(RaceHold.Instance);
    }

    private object? RacerKey(LoadableAsset asset)
    {
        foreach (var entry in _racers)
        {
            if (ReferenceEquals(entry.Value, asset))
                return entry.Key;
        }
        return null;
    }

    private void DropRacer(object key)
    {
        if (!_racers.Remove(key, out var racer))
            return;
        racer.RemoveRequest(RaceHold.Instance);
        ScheduleUnload(racer, 0f);
    }

    internal override void OnAssetAnswered(LoadableAsset asset)
    {
        lock (VariantLock)
        {
            if (asset is A whole && asset.LoadState == AssetLoadState.FullyLoaded && _merging.ContainsKey(whole))
            {
                MoveOnto(whole);
                return;
            }
            if (RacerKey(asset) is { } key)
            {
                _racers.Remove(key);
                if (_variants.TryGetValue(key, out var slow) && !ReferenceEquals(slow, asset))
                {
                    Logger.Log($"AssetVariantManager: {asset.AssetURL} answered before {slow.AssetURL}, everyone waiting moves to it");
                    Promote(key, slow, (A)asset);
                }
                return;
            }
            object? answered = null;
            foreach (var entry in _variants)
            {
                if (ReferenceEquals(entry.Value, asset))
                {
                    answered = entry.Key;
                    break;
                }
            }
            if (answered != null)
                DropRacer(answered);
        }
    }

    // under VariantLock
    private A Make(object key, IAssetVariantDescriptor? descriptor, Uri url)
    {
        var asset = new A { VariantManager = this, TargetVariant = descriptor };
        asset.InitializeStatic(url, AssetManager);
        _variants[key] = asset;
        _since[key] = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_tried.TryGetValue(key, out var tried))
            _tried[key] = tried = new HashSet<string>(StringComparer.Ordinal);
        tried.Add(url.OriginalString);
        return asset;
    }

    private bool Tried(object key, Uri url) => _tried.TryGetValue(key, out var tried) && tried.Contains(url.OriginalString);

    // under VariantLock, fresh load from another address and everyone holding the failed one moves onto it
    private A Replace(object key, A failed, Uri url)
    {
        var moving = new List<IAssetRequester>();
        failed.CollectRequesters(moving);
        foreach (var requester in moving)
            failed.RemoveRequest(requester);
        var fresh = Make(key, failed.TargetVariant, url);
        ScheduleUnload(failed, 0f);
        Logger.Log($"AssetVariantManager: {failed.AssetURL} failed, asking {url} for the same content ({moving.Count} waiting)");
        foreach (var requester in moving)
            fresh.TryAddRequest(requester);
        return fresh;
    }

    internal override void OnAssetFailed(LoadableAsset asset)
    {
        lock (VariantLock)
        {
            if (RacerKey(asset) is { } racing)
            {
                DropRacer(racing);
                return;
            }
            // failed local ladders leave each address on its originating machines variants - xlinka
            if (asset is A failedOwn && _merging.Remove(failedOwn))
            {
                failedOwn.RemoveRequest(RaceHold.Instance);
                return;
            }
            foreach (var entry in _variants)
            {
                if (!ReferenceEquals(entry.Value, asset))
                    continue;
                // the second address is already being tried, everyone waits on that one instead
                if (_racers.Remove(entry.Key, out var running))
                {
                    Promote(entry.Key, entry.Value, running);
                    return;
                }
                var other = _addresses.Find(a => !Tried(entry.Key, a) && Fits(entry.Key, a));
                if (other != null)
                    Replace(entry.Key, entry.Value, other);
                return;
            }
        }
    }

    public override void RemoveRequest(IAssetRequester requester, IAssetVariantDescriptor? descriptor)
    {
        object variant = descriptor ?? DefaultKey;
        lock (VariantLock)
        {
            foreach (var (key, asset) in _variants.ToList())
            {
                if (!Equals(key, variant) && !(key is MachineKey m && Equals(m.Variant, variant)))
                    continue;
                asset.RemoveRequest(requester);
                if (asset.ActiveRequestCount <= 0)
                {
                    DropRacer(key);
                    ScheduleUnload(asset, asset.UnloadDelay);
                }
            }
        }
    }

    // old instance unloads on its delay so a draw this frame keeps a live resource. false while held
    // a texture sits under one entry per machine till its own ladder lands, so every entry of the variant counts
    // find them like RemoveRequest does, looking up the bare variant misses those and a re-request gets the old one -xlinka
    internal override bool Forget(IAssetVariantDescriptor? descriptor)
    {
        object variant = descriptor ?? DefaultKey;
        bool emptied;
        lock (VariantLock)
        {
            var keys = new List<object>();
            foreach (var (key, asset) in _variants)
            {
                if (!Equals(key, variant) && !(key is MachineKey m && Equals(m.Variant, variant)))
                    continue;
                if (asset.ActiveRequestCount > 0)
                    return false;
                keys.Add(key);
            }
            if (keys.Count == 0)
                return true;
            foreach (var key in keys)
            {
                _variants.Remove(key);
                _tried.Remove(key);
                _since.Remove(key);
                DropRacer(key);
            }
            emptied = _variants.Count == 0;
        }
        if (emptied)
            AssetManager.ScheduleVariantManagerRemoval(new AssetID(AssetURL, typeof(A)));
        return true;
    }

    internal override void CollectFailed(List<IAssetRequester> into)
    {
        lock (VariantLock)
        {
            foreach (var variant in _variants.Values)
            {
                if (variant.LoadState == AssetLoadState.Failed)
                    variant.CollectRequesters(into);
            }
        }
    }

    internal override void OnAssetUnloaded(LoadableAsset asset)
    {
        bool emptied;
        lock (VariantLock)
        {
            object? foundKey = null;
            foreach (var entry in _variants)
            {
                if (entry.Value == asset)
                {
                    foundKey = entry.Key;
                    break;
                }
            }
            if (foundKey == null)
                return;

            _variants.Remove(foundKey);
            _tried.Remove(foundKey);
            _since.Remove(foundKey);
            DropRacer(foundKey);
            emptied = _variants.Count == 0;
        }

        // outside VariantLock, ScheduleVariantManagerRemoval takes the manager lock and AssetManager.Update takes the
        // manager lock then VariantLock via RequestCount
        // nesting them here would invert the lock order, dont fucking touch it
        if (emptied)
            AssetManager.ScheduleVariantManagerRemoval(new AssetID(AssetURL, typeof(A)));
    }
}
