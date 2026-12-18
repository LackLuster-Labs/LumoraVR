// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Core.Assets;

public abstract class DynamicAssetProvider<A> : AssetProvider<A>, IProceduralAssetProvider where A : Asset, new()
{
    private A _asset = null!;

    public readonly Sync<bool> HighPriorityIntegration;

    public bool LocalManualUpdate { get; set; }

    public override A Asset => _asset;

    public override bool IsAssetAvailable => _asset != null;

    protected DynamicAssetProvider()
    {
        HighPriorityIntegration = new Sync<bool>(this, false);
    }

    // no-op unless LocalManualUpdate is set
    public void RunManualUpdate()
    {
        if (!LocalManualUpdate)
        {
            throw new InvalidOperationException("This asset provider is not configured for manual updates.");
        }
        RunAssetUpdate();
    }

    protected override void UpdateAsset()
    {
        if (!LocalManualUpdate)
        {
            RunAssetUpdate();
        }
    }

    private void RunAssetUpdate()
    {
        // an update queued before the provider went runs after its members are disposed. it read a list that was gone
        // and made a fresh asset nothing would ever free - xlinka
        if (IsDestroyed)
            return;
        Lumora.Core.Logging.Logger.Debug($"DynamicAssetProvider.RunAssetUpdate: [{GetType().Name}] Starting");
        bool isNew = _asset == null;
        if (isNew)
        {
            _asset = new A();
            _asset.InitializeDynamic();
            _asset.SetOwner(this);
            OnAssetCreated(_asset);
            Lumora.Core.Logging.Logger.Debug($"DynamicAssetProvider.RunAssetUpdate: [{GetType().Name}] Created new asset");
        }
        _asset!.HighPriorityIntegration = HighPriorityIntegration.Value;
        Lumora.Core.Logging.Logger.Debug($"DynamicAssetProvider.RunAssetUpdate: [{GetType().Name}] Calling UpdateAsset(_asset)");
        UpdateAsset(_asset);

        // so MeshRenderer re-applies the material
        AssetUpdated();
    }

    protected override void FreeAsset()
    {
        if (_asset != null)
        {
            _asset.Unload();
            _asset = null!;
            OnAssetCleared();
            AssetRemoved();
        }
    }

    protected abstract void OnAssetCreated(A asset);

    protected abstract void UpdateAsset(A asset);

    protected abstract void OnAssetCleared();

    // safe from any thread, Godot work deferred to main
    protected new void MarkChangeDirty()
    {
        if (AssetReferenceCount > 0)
        {
            // sync field changes fire on the SyncLoop thread so defer UpdateAsset, Godot resources only get touched
            // on main, fussy bastard
            var world = World;
            if (world == null)
            {
                UpdateAsset();
                return;
            }
            // only one queued update at a time, it reads the provider state when it runs. otherwise changes landing
            // together queue one update each -xlinka
            if (Interlocked.Exchange(ref _updateQueued, 1) == 0)
                world.RunSynchronously(_queuedUpdate ??= RunQueuedUpdate);
        }
    }

    private int _updateQueued;
    private Action? _queuedUpdate;

    private void RunQueuedUpdate()
    {
        Volatile.Write(ref _updateQueued, 0);
        UpdateAsset();
    }
}
