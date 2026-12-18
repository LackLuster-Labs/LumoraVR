// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Networking;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

public class AssetManager : IDisposable
{
    private bool _disposing;

    // deduped by (URL, type), guarded by _managerLock
    private readonly Dictionary<AssetID, AssetVariantManager> _variantManagers = new();
    private readonly List<AssetID> _managersToRemove = new();
    private readonly object _managerLock = new();

    // assets use this, not the global Engine.Current
    public Engine Engine { get; }

    // one source-format parse at a time, Assimp and friends, concurrent parses gain fuck all and page the machine
    // baked .lmesh reads must never take this, the gate would queue a whole scene load behind one FBX -xlinka
    internal static readonly System.Threading.SemaphoreSlim SourceParseGate = new(1, 1);

    public AssetManager(Engine engine)
    {
        Engine = engine;
    }

    public Task InitializeAsync()
    {
        Logger.Log("AssetManager: Initialized");
        return Task.CompletedTask;
    }

    // AssetFetcher resolves the scheme, local/file/http/builtin/peer
    // completion fires on the thread pumping ProcessQueue, the world update loop
    public Task<byte[]> RequestGather(Uri assetURL)
    {
        if (assetURL == null)
            return Task.FromResult<byte[]>(null!);

        // TrySetResult runs inside the world update so inline continuations would decode a whole bloody batch in one frame -xlinka
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        // OriginalString not ToString(), Uri lowercases the authority for fucks sake and for local:// thats the
        // owning machines id
        // peer transfer matches that id case-sensitively against MachineID, lowercased only our own cache can serve it -xlinka
        AssetFetcher.FetchAsset(assetURL.OriginalString, bytes => tcs.TrySetResult(bytes));
        return tcs.Task;
    }

    // one instance per URL and type, local:// addresses of the same bytes share one too, see AssetID
    // loads on the first request and lives until every requester lets go
    public void RequestAsset<A>(Uri assetURL, IAssetRequester requester, IAssetVariantDescriptor? descriptor = null) where A : LoadableAsset, new()
    {
        if (assetURL == null || requester == null)
            return;

        var key = new AssetID(assetURL, typeof(A));
        AssetVariantManager manager;
        lock (_managerLock)
        {
            if (!_variantManagers.TryGetValue(key, out manager!))
            {
                manager = new AssetVariantManager<A>(assetURL, this);
                _variantManagers[key] = manager;
            }
        }
        manager.RequestAsset(requester, descriptor, assetURL);
    }

    public void ReleaseAsset<A>(Uri assetURL, IAssetRequester requester, IAssetVariantDescriptor? descriptor = null) where A : LoadableAsset, new()
    {
        if (assetURL == null || requester == null)
            return;

        AssetVariantManager? manager;
        lock (_managerLock)
        {
            _variantManagers.TryGetValue(new AssetID(assetURL, typeof(A)), out manager);
        }
        manager?.RemoveRequest(requester, descriptor);
    }

    // for a reload that must decode again. false while something still holds it
    internal bool Forget<A>(Uri assetURL, IAssetVariantDescriptor? descriptor) where A : LoadableAsset, new()
    {
        AssetVariantManager? manager;
        lock (_managerLock)
        {
            _variantManagers.TryGetValue(new AssetID(assetURL, typeof(A)), out manager);
        }
        return manager == null || manager.Forget(descriptor);
    }

    internal void CollectFailed(AssetID id, List<IAssetRequester> into)
    {
        AssetVariantManager? manager;
        lock (_managerLock)
        {
            _variantManagers.TryGetValue(id, out manager);
        }
        manager?.CollectFailed(into);
    }

    // variant manager calls this once its asset unloads. removal waits for Update so an unload task thread never
    // mutates the dict mid-iteration
    internal void ScheduleVariantManagerRemoval(AssetID id)
    {
        lock (_managerLock)
        {
            _managersToRemove.Add(id);
        }
    }

    // TODO move gather completion off the world loop - xlinka
    public void Update(float deltaTime)
    {
        TexturePixelCache.Tick();
        PixelBuffers.Tick();
        LateCloudParts.Tick(this);
        AssetUnloads.Pump();

        lock (_managerLock)
        {
            if (_managersToRemove.Count == 0)
                return;

            foreach (var id in _managersToRemove)
            {
                if (_variantManagers.TryGetValue(id, out var manager) && manager.RequestCount == 0)
                    _variantManagers.Remove(id);
            }
            _managersToRemove.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposing)
            return;

        _disposing = true;
        AssetUnloads.Drain();
        VariantWorkers.Shutdown();
        Logger.Log("AssetManager: Disposed");
    }
}
