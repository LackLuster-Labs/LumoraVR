// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

public abstract class AssetProvider<A> : Component, IAssetProvider<A> where A : Asset, new()
{
    private HashSet<IAssetRef> references = new HashSet<IAssetRef>();
    private HashSet<IAssetRef> updatedListeners = null!;
    // null until some reference is a wearer via SetWearer, then holds every reference that isnt
    // an update that changes nothing a wearer reads only goes to these -xlinka
    private HashSet<IAssetRef>? _notWearing;
    private Action _sendAssetCreatedDelegate = null!;
    private Action _sendAssetUpdatedDelegate = null!;
    private Action _sendAssetRemovedDelegate = null!;
    private bool _refreshing;
    private bool _refreshQueued;

    // PROPERTIES

    public int AssetReferenceCount => references.Count;
    public abstract A Asset { get; }
    public IAsset GenericAsset => Asset;
    public abstract bool IsAssetAvailable { get; }
    public IEnumerable<IAssetRef> References => references;

    // REFERENCE MANAGEMENT

    public void ReferenceSet(IAssetRef reference)
    {
        if (IsDestroyed) return;

        LumoraLogger.Debug($"AssetProvider.ReferenceSet: [{GetType().Name}] Adding reference, count before: {references.Count}");
        if (!references.Add(reference))
            return;
        _notWearing?.Add(reference);
        if (_asleep)
            UpdateSleep();
        if (references.Count == 1)
        {
            LumoraLogger.Debug($"AssetProvider.ReferenceSet: [{GetType().Name}] First reference added, triggering RefreshAssetState");
            RefreshOnWorldThread();
        }
    }

    public void ReferenceFreed(IAssetRef reference)
    {
        if (IsDestroyed) return;

        references.Remove(reference);
        _notWearing?.Remove(reference);
        if (_dormantRefs != null)
        {
            _dormantRefs.Remove(reference);
            UpdateSleep();
        }
        if (references.Count == 0)
        {
            _notWearing = null;
            RefreshOnWorldThread();
        }
    }

    // dormant providers remain asleep after their last reference leaves
    // a live reference wakes them; sleep state is local only - xlinka
    private HashSet<IAssetRef>? _dormantRefs;
    private bool _asleep;

    public bool IsAsleep => _asleep;

    public void SetDormant(IAssetRef reference, bool dormant)
    {
        if (IsDestroyed || references == null)
            return;
        if (dormant)
        {
            if (!references.Contains(reference) || !(_dormantRefs ??= new HashSet<IAssetRef>()).Add(reference))
                return;
        }
        else if (_dormantRefs == null || !_dormantRefs.Remove(reference))
            return;
        UpdateSleep();
    }

    private void UpdateSleep()
    {
        bool asleep = references.Count > 0
            ? _dormantRefs != null && _dormantRefs.Count >= references.Count
            : _asleep;
        if (asleep == _asleep)
            return;
        _asleep = asleep;
        OnSleepChanged(asleep);
        SleepInputs(asleep);
    }

    protected virtual void OnSleepChanged(bool asleep)
    {
    }

    // refs this provider builds its own asset from. told again on every change while asleep so a ref repointed
    // meanwhile goes back to sleep too, has to be safe to repeat
    protected virtual void SleepInputs(bool asleep)
    {
    }

    // only pictures follow, a shader source or anything else a rebuild would wait on stays put -xlinka
    protected void SleepPictureRefs(bool asleep, IEnumerable<IAssetRef>? nested = null)
    {
        int count = SyncMemberCount;
        for (int i = 0; i < count; i++)
        {
            if (GetSyncMember(i) is IAssetRef reference)
                SleepPicture(reference, asleep);
        }
        if (nested == null)
            return;
        foreach (var reference in nested)
            SleepPicture(reference, asleep);
    }

    private static void SleepPicture(IAssetRef reference, bool asleep)
    {
        if (reference.Target is IAssetProvider<TextureAsset> picture)
            picture.SetDormant(reference, asleep);
    }

    public void SetWearer(IAssetRef reference, bool wearer)
    {
        if (IsDestroyed || !references.Contains(reference))
            return;
        if (wearer)
            (_notWearing ??= new HashSet<IAssetRef>(references)).Remove(reference);
        else
            _notWearing?.Add(reference);
    }

    // off the world thread defer, a guests sync thread holds the world and a hook waiting on main deadlocks the whole
    // fucking thing
    // before first update the thread is unknown so a thread holding the world counts as the sync thread -xlinka
    private void RefreshOnWorldThread()
    {
        var world = World;
        if (world == null || (world.WorldThreadId == 0 && world.HookManager?.HeldByCurrentThread != true))
        {
            RefreshAssetState();
            return;
        }
        if (_refreshQueued)
            return;
        if (world.IsOnWorldThread && AssetRefreshQueue.TryRunNow(world, _refreshNow ??= RefreshAssetState))
            return;
        _refreshQueued = true;
        AssetRefreshQueue.Enqueue(world, _refreshQueuedRun ??= RunQueuedRefresh);
    }

    // cached delegates, a material changing every frame refreshes through here every frame
    private Action? _refreshNow;
    private Action? _refreshQueuedRun;

    private void RunQueuedRefresh()
    {
        _refreshQueued = false;
        if (!IsDestroyed)
            RefreshAssetState();
    }

    public void RegisterUpdateListener(IAssetRef reference)
    {
        if (IsDestroyed) return;

        if (updatedListeners == null)
        {
            updatedListeners = new HashSet<IAssetRef>();
        }
        updatedListeners.Add(reference);
    }

    public void UnregisterUpdateListener(IAssetRef reference)
    {
        if (IsDestroyed) return;
        updatedListeners?.Remove(reference);
    }

    // LIFECYCLE

    public override void OnDestroy()
    {
        FreeAsset();
        base.OnDestroy();
    }

    public override void OnChanges()
    {
        LumoraLogger.Debug($"AssetProvider.OnChanges: [{GetType().Name}] Called, refCount={AssetReferenceCount}");
        if (_asleep)
            SleepInputs(true);
        RefreshOnWorldThread();
    }

    // ASSET STATE MANAGEMENT

    private void RefreshAssetState()
    {
        // re-entry guard, a Sync write-back in ApplyChanges loops OnChanges -> Update -> ApplyChanges -> OnChanges
        // round and round -xlinka
        if (_refreshing) return;
        _refreshing = true;
        // queued refreshes run outside any component pass, what the asset writes back is still this provider's own
        using var keep = World?.DataModelPermissions?.EnterOwnUpkeep(this) ?? default;
        try
        {
            if (AssetReferenceCount == 0 && IsAssetAvailable)
            {
                FreeAsset();
            }
            else if (AssetReferenceCount > 0)
            {
                UpdateAsset();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    protected abstract void FreeAsset();
    protected abstract void UpdateAsset();

    // ASSET EVENTS

    protected void AssetCreated()
    {
        if (IsDestroyed || references.Count == 0) return;
        DispatchNotification(GetSendAssetCreatedDelegate());
    }

    protected void AssetUpdated()
    {
        if (IsDestroyed) return;
        if (references.Count == 0 && (updatedListeners == null || updatedListeners.Count == 0))
            return;
        DispatchNotification(GetSendAssetUpdatedDelegate());
    }

    public void NotifyAssetUpdated() => AssetUpdated();

    protected void AssetRemoved()
    {
        if (IsDestroyed || references.Count == 0) return;
        DispatchNotification(GetSendAssetRemovedDelegate());
    }

    private void DispatchNotification(Action action)
    {
        var world = World;
        if (world != null)
        {
            world.RunSynchronously(action);
        }
        else
        {
            action();
        }
    }

    private Action GetSendAssetCreatedDelegate()
    {
        if (_sendAssetCreatedDelegate == null)
            _sendAssetCreatedDelegate = ((IAssetProvider)this).SendAssetCreated;
        return _sendAssetCreatedDelegate;
    }

    private Action GetSendAssetUpdatedDelegate()
    {
        if (_sendAssetUpdatedDelegate == null)
            _sendAssetUpdatedDelegate = ((IAssetProvider)this).SendAssetUpdated;
        return _sendAssetUpdatedDelegate;
    }

    private Action GetSendAssetRemovedDelegate()
    {
        if (_sendAssetRemovedDelegate == null)
            _sendAssetRemovedDelegate = ((IAssetProvider)this).SendAssetRemoved;
        return _sendAssetRemovedDelegate;
    }

    void IAssetProvider.SendAssetCreated()
    {
        LumoraLogger.Debug($"AssetProvider.SendAssetCreated: [{GetType().Name}] IsDestroyed={IsDestroyed}, refCount={references?.Count ?? 0}");
        if (IsDestroyed) return;

        foreach (IAssetRef reference in references!)
        {
            LumoraLogger.Debug($"AssetProvider.SendAssetCreated: [{GetType().Name}] Notifying reference {reference.GetType().Name}");
            reference.AssetUpdated();
        }
    }

    // true when the wearers already draw the current state, then only references that read more get the update
    protected virtual bool WearUnchanged() => false;

    void IAssetProvider.SendAssetUpdated()
    {
        if (IsDestroyed) return;

        // value changes inside a material its wearers keep, the renderer reads them from the material object they
        // already wear
        // so a grass material on 31,776 renderers doesnt push every bloody one through its change pass and hook -xlinka
        var told = WearUnchanged() && _notWearing != null ? _notWearing : references;
        foreach (IAssetRef reference in told)
        {
            reference.AssetUpdated();
        }

        if (updatedListeners == null)
            return;

        foreach (IAssetRef updatedListener in updatedListeners)
        {
            if (references.Contains(updatedListener))
                continue;
            updatedListener.AssetUpdated();
        }
    }

    void IAssetProvider.SendAssetRemoved()
    {
        if (references == null) return;

        foreach (IAssetRef reference in references)
        {
            reference.AssetUpdated();
        }

        if (updatedListeners != null)
        {
            foreach (IAssetRef updatedListener in updatedListeners)
            {
                if (references.Contains(updatedListener))
                    continue;
                updatedListener.AssetUpdated();
            }
        }

        if (IsDestroyed)
        {
            references.Clear();
            references = null!;
            _notWearing = null;
        }
    }

    protected virtual Uri ProcessURL(Uri assetURL)
    {
        if (assetURL == null)
        {
            LumoraLogger.Debug("AssetProvider.ProcessURL: URL is null");
            return null!;
        }

        LumoraLogger.Debug($"AssetProvider.ProcessURL: Processing {assetURL} (scheme: {assetURL.Scheme})");

        if (AssetFiles.IsNetworkPath(assetURL))
        {
            LumoraLogger.Warn($"AssetProvider: refused a file address on another machine ({assetURL.Host})");
            return null!;
        }

        if (assetURL.Scheme == "lumdb")
        {
            var filename = GetUriRelativePath(assetURL);
            if (string.IsNullOrEmpty(filename))
            {
                LumoraLogger.Warn($"AssetProvider: Invalid lumdb URI: {assetURL}");
                return null!;
            }
            assetURL = new Uri($"lumora:///{filename}");
        }

        if (assetURL.Scheme == "lumora")
        {
            var hash = Persistence.CloudAssetPacker.HashOf(assetURL.OriginalString);
            if (string.IsNullOrEmpty(hash))
            {
                var filename = GetUriRelativePath(assetURL);
                if (!string.IsNullOrEmpty(filename) && assetURL.AbsolutePath == "/")
                    assetURL = new Uri($"lumora:///{filename}");
                return assetURL;
            }
            // held locally, read through the database by address since the file on disk is sealed, so pass the
            // address on, never the file
            var held = $"local://cloud/{hash}";
            if (Engine.Current?.LocalDB?.Exists(held) == true)
                return new Uri(held);
            // hash shipped with this build is served from the build, never fetched
            var builtin = BuiltinAssetRegistry.ResUriFor(hash);
            if (builtin != null)
                return ProcessURL(new Uri(builtin));
            return new Uri(Lumora.Nexus.Cloud.Cdn.ServiceConfig.Current.GetContentUrl(hash));
        }

        if (assetURL.Scheme is "lumres" or "res")
        {
            var resourceRoot = Engine.Current?.ResourceRoot;
            if (string.IsNullOrWhiteSpace(resourceRoot))
            {
                LumoraLogger.Warn($"AssetProvider: Resource root not set; cannot resolve {assetURL}");
                return null!;
            }

            // CASE-SAFE. System.Uri lowercases the authority for some fucking reason so new
            // Uri("res://Assets/...").Host == "assets"
            // breaks on case-sensitive filesystems like a Linux export. path comes straight from the original string -xlinka
            var relativePath = GetResRelativePathPreservingCase(assetURL);
            if (string.IsNullOrEmpty(relativePath))
            {
                LumoraLogger.Warn($"AssetProvider: Invalid resource URI: {assetURL}");
                return null!;
            }

            // a refresh runs on the world thread and an icon's took 971 ms with the machine paging, every one of these
            // asked the disk again. what the game folder holds doesnt change while it runs, so each path is asked once
            // -xlinka
            string key = resourceRoot + "|" + relativePath;
            if (!ResolvedResources.TryGetValue(key, out var filePath))
            {
                filePath = ResolveResourcePath(resourceRoot, relativePath);
                // expected in a .pck export, bytes live in the VFS and the asset hook loads it through ResourceLoader
                // Debug not Warn, its not a problem -xlinka
                if (filePath != null && !File.Exists(filePath))
                    LumoraLogger.Debug($"AssetProvider: Resource not on disk at '{filePath}' for {assetURL} (loads from pack)");
                if (ResolvedResources.Count >= 4096)
                    ResolvedResources.Clear();
                ResolvedResources[key] = filePath;
            }
            if (filePath == null)
            {
                LumoraLogger.Warn($"AssetProvider: refused a resource address that leaves the game folder: {assetURL}");
                return null!;
            }
            return new Uri(filePath);
        }

        if (assetURL.Scheme == "local")
        {
            // keep unresolved local:// addresses so gather can retrieve missing content from peers - xlinka
            return assetURL;
        }

        if (assetURL.IsFile && !File.Exists(assetURL.LocalPath))
        {
            if (TryResolveStaleProjectFileUri(assetURL, out var resolvedUri))
            {
                LumoraLogger.Warn($"AssetProvider: Remapped stale file URI '{assetURL}' to '{resolvedUri.LocalPath}'");
                return resolvedUri;
            }
        }

        return assetURL;
    }

    // one per asset type, keyed by root and path, null for a refused path
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> ResolvedResources = new(StringComparer.Ordinal);

    // null when the path climbs out of the game folder or names a drive or share of its own, a res address comes from
    // world data like any other and must not read the rest of the disk
    private static string? ResolveResourcePath(string resourceRoot, string relativePath)
    {
        relativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var filePath = Path.Combine(resourceRoot, relativePath);
        // checked on the full forms only, the hooks strip the root as given so the path handed on keeps its shape
        try
        {
            string root = Path.GetFullPath(resourceRoot);
            string inside = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(filePath).StartsWith(inside, StringComparison.OrdinalIgnoreCase))
                return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        return ResolveExistingPathCaseInsensitive(filePath) ?? filePath;
    }

    private static bool TryResolveStaleProjectFileUri(Uri uri, out Uri resolvedUri)
    {
        resolvedUri = null!;

        var resourceRoot = Engine.Current?.ResourceRoot;
        if (string.IsNullOrWhiteSpace(resourceRoot))
        {
            return false;
        }

        var candidates = new[]
        {
            uri.LocalPath,
            Uri.UnescapeDataString(uri.AbsolutePath)
        };

        foreach (var candidate in candidates)
        {
            var relativePath = TryGetPathAfterProjectRoot(candidate);
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                continue;
            }

            var filePath = ResolveResourcePath(resourceRoot, relativePath);
            if (filePath != null && File.Exists(filePath))
            {
                resolvedUri = new Uri(filePath);
                return true;
            }
        }

        return false;
    }

    private static string TryGetPathAfterProjectRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null!;
        }

        var normalized = path.Replace('\\', '/');
        const string marker = "/LumoraGodot/";
        var index = normalized.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null!;
        }

        return normalized.Substring(index + marker.Length);
    }

    private static string ResolveExistingPathCaseInsensitive(string path)
    {
        if (File.Exists(path))
        {
            return path;
        }

        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return null!;
        }

        var current = root;
        var remainder = path.Substring(root.Length);
        var segments = remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var segment in segments)
        {
            var direct = Path.Combine(current, segment);
            if (Directory.Exists(direct) || File.Exists(direct))
            {
                current = direct;
                continue;
            }

            if (!Directory.Exists(current))
            {
                return null!;
            }

            string match = null!;
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                if (string.Equals(Path.GetFileName(entry), segment, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }

            if (match == null)
            {
                return null!;
            }

            current = match;
        }

        return File.Exists(current) ? current : null!;
    }

    private static string GetUriRelativePath(Uri uri)
    {
        var path = uri.AbsolutePath.TrimStart('/');
        if (string.IsNullOrEmpty(path))
        {
            return uri.Host;
        }

        if (string.IsNullOrEmpty(uri.Host))
        {
            return path;
        }

        return $"{uri.Host}/{path}";
    }

    // relative path of a res://lumres:// URI with original case intact
    // Uri lowercases the authority and that silently fucks case-sensitive filesystems like Linux exports, so read
    // OriginalString -xlinka
    private static string GetResRelativePathPreservingCase(Uri uri)
    {
        var original = uri.OriginalString;
        if (!string.IsNullOrEmpty(original))
        {
            int schemeIdx = original.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx >= 0)
                return original.Substring(schemeIdx + 3).TrimStart('/');
        }
        return GetUriRelativePath(uri);
    }
}

