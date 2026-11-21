// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

public abstract class StaticAssetProvider<A> : AssetProvider<A>, IAssetRequester, IUrlAssetProvider, IAssetReload, ILoadRanked
    where A : LoadableAsset, new()
{
    public readonly Sync<Uri> URL;

    private A? _asset;
    private Uri? _letGoUrl;
    private IAssetVariantDescriptor? _letGoVariant;
    private Uri? _requestedSourceUrl;                  // URL.Value the current request was issued for
    private Uri? _resolvedUrl;                          // ProcessURL result, the RequestAsset key
    private IAssetVariantDescriptor? _requestedVariant; // descriptor the current request was issued for
    private readonly object _lock = new();

    public override A Asset =>
        (_asset != null && IsLoaded(_asset)) ? _asset : null!;

    public override bool IsAssetAvailable =>
        _asset != null && URL.Value == _requestedSourceUrl && IsLoaded(_asset);

    private static bool IsLoaded(A asset) =>
        asset.LoadState is AssetLoadState.PartiallyLoaded or AssetLoadState.FullyLoaded;

    // a FAILED load is not pending, nothing more is coming so loading skins have to stop. no URL isnt pending either -xlinka
    public Uri? SourceUrl => URL.Value;

    // parking releases local resources while retaining references and never syncs - xlinka
    private bool _parked;

    public bool IsParkedLocally => _parked;

    public void ParkLocally(bool parked)
    {
        if (_parked == parked || IsDestroyed)
            return;
        _parked = parked;
        MarkChangeDirty();
    }

    // asleep, see AssetProvider.IsAsleep. let go like a parked one, kept apart so the budget unparking cant wake it
    private bool _dormant;

    protected override void OnSleepChanged(bool asleep)
    {
        if (_dormant == asleep || IsDestroyed)
            return;
        _dormant = asleep;
        MarkChangeDirty();
    }

    public bool IsLoadPending
    {
        get
        {
            if (URL.Value == null || _parked || _dormant)
                return false;
            var asset = _asset;
            if (asset != null && asset.LoadState == AssetLoadState.Failed)
                return false;
            return !IsAssetAvailable;
        }
    }

    // Asset hides a failed instance so this is the only way to get the reason. a changed address doesnt count as failed
    public string? LoadFailure
    {
        get
        {
            var asset = _asset;
            if (asset == null || asset.LoadState != AssetLoadState.Failed || URL.Value != _requestedSourceUrl)
                return null;
            return asset.LoadFailureReason ?? $"could not load {URL.Value}";
        }
    }

    public string LoadStateDescription
    {
        get
        {
            var asset = _asset;
            string state = URL.Value == null ? "no url"
                : asset == null ? (_resolvedUrl == null ? "not requested" : "requested, no asset yet")
                : asset.LoadState.ToString();
            return $"{state}, refs={AssetReferenceCount}";
        }
    }

    protected StaticAssetProvider()
    {
        URL = new Sync<Uri>(this, null!);
        URL.OnChanged += _ => OnUrlChanged();
    }

    private void OnUrlChanged()
    {
        if (AssetReferenceCount > 0)
            UpdateAsset();
        else if (typeof(A) == typeof(TextureAsset) && World is { IsAuthority: false, State: not World.WorldState.Running })
            CloudVariants.Prewarm(URL.Value);
    }

    // variant descriptor like wrap and mipmap options, null = default variant
    // recomputed every refresh, a change re-requests the asset
    protected virtual IAssetVariantDescriptor? GetVariantDescriptor() => null;

    // parked before it ever loaded, an avatar the budget leaves out on arrival requests nothing at all
    protected virtual bool ParkedOnArrival => false;

    protected override void UpdateAsset()
    {
        if (_parked || ParkedOnArrival)
        {
            // refused on arrival counts as parked too or the unpark finds nothing to flip, never asks again and the
            // body sits behind its arrival figure for good, ffs -xlinka
            _parked = true;
            FreeAsset();
            return;
        }
        if (_dormant)
        {
            if (_resolvedUrl != null || _asset != null)
                FreeAsset();
            return;
        }
        Uri resolved = ProcessURL(URL.Value);
        IAssetVariantDescriptor? variant = GetVariantDescriptor();

        lock (_lock)
        {
            if (resolved == _resolvedUrl && Equals(variant, _requestedVariant))
                return; // already requested for this resolved URL + variant

            ReleaseCurrent();
            _requestedSourceUrl = URL.Value;
            _resolvedUrl = resolved;
            _requestedVariant = variant;
        }

        if (resolved == null)
        {
            AssetRemoved();
            return;
        }

        var manager = Engine.Current?.AssetManager;
        if (manager == null)
        {
            LumoraLogger.Warn($"StaticAssetProvider[{GetType().Name}]: no AssetManager; cannot request {resolved}");
            return;
        }

        manager.RequestAsset<A>(resolved, this, variant);
    }

    protected override void FreeAsset()
    {
        lock (_lock)
        {
            ReleaseCurrent();
        }
        AssetRemoved();
    }

    // under _lock
    private void ReleaseCurrent()
    {
        if (_resolvedUrl != null)
            Engine.Current?.AssetManager?.ReleaseAsset<A>(_resolvedUrl, this, _requestedVariant);

        _asset = null;
        _requestedSourceUrl = null;
        _resolvedUrl = null;
        _requestedVariant = null;
    }

    Uri? IAssetReload.Held
    {
        get
        {
            lock (_lock)
                return _resolvedUrl;
        }
    }

    Uri? IAssetReload.LetGo()
    {
        lock (_lock)
        {
            _letGoUrl = _resolvedUrl;
            _letGoVariant = _requestedVariant;
            if (_letGoUrl == null)
                return null;
            ReleaseCurrent();
        }
        AssetRemoved();
        return _letGoUrl;
    }

    bool IAssetReload.Drop()
    {
        var url = _letGoUrl;
        return url == null || (Engine.Current?.AssetManager?.Forget<A>(url, _letGoVariant) ?? true);
    }

    void IAssetReload.AskAgain()
    {
        _letGoUrl = null;
        _letGoVariant = null;
        if (!IsDestroyed && AssetReferenceCount > 0)
            UpdateAsset();
    }

    void ILoadRanked.OfferRank(double rank) => _asset?.OfferRank(rank);

    // IAssetRequester, called by the asset's variant manager

    void IAssetRequester.AssignAsset(Asset asset) => _asset = (A)asset;

    void IAssetRequester.AssetLoadStateUpdated(Asset asset)
    {
        if (asset != _asset)
            return;

        // AssetCreated/AssetUpdated/AssetRemoved marshal to main themselves, safe on the asset's background load thread
        switch (asset.LoadState)
        {
            case AssetLoadState.PartiallyLoaded:
            case AssetLoadState.FullyLoaded:
                AssetCreated();
                AssetUpdated();
                break;
            case AssetLoadState.Unloaded:
                if (_asset == asset)
                    _asset = null;
                AssetRemoved();
                break;
            case AssetLoadState.Failed:
                AssetUpdated();
                LateCloudParts.Failed((LoadableAsset)asset);
                break;
        }
    }
}
