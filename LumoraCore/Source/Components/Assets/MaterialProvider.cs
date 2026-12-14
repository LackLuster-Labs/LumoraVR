// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public abstract class MaterialProvider : DynamicAssetProvider<MaterialAsset>, IPrimaryColorSource, ILoadRanked
{
    private Action _assetUpdatedCallback = null!;
    private bool _applying;

    // indices of this materials asset refs, resolved once off the sync-member table, cached field array, short scan,
    // no reflection
    // read on the arrival notice that re-drives a renderer, never per frame -xlinka
    private int[] _assetRefMembers = null!;

    protected abstract MaterialType MaterialType { get; }

    public virtual bool UseLoadingPlaceholder => true;

    // first usable albedo is enough, other maps can finish later. not the shader though, without one the platform
    // draws plain bloody white -xlinka
    public bool DisplayReady => Asset is not { ShaderStillArriving: true } && TexturesDisplayReady;

    // material has its own stand-in to show while the shader compiles
    public virtual bool HasShaderStandIn => false;

    public bool ShowableNow => HasShaderStandIn ? TexturesDisplayReady : DisplayReady;

    public bool TexturesDisplayReady => this is ICommonMaterial common && common.MainTexture != null
        ? !AssetReadiness.IsPending(common.MainTexture, inspectDependencies: false)
        : DependenciesReady;

    // material asset exists from first reference so IsAssetAvailable doesnt mean ready, easy trap
    public bool DependenciesReady
    {
        get
        {
            var members = _assetRefMembers ??= CollectAssetRefMembers();
            for (int i = 0; i < members.Length; i++)
            {
                if (GetSyncMember(members[i]) is IAssetRef reference
                    && AssetReadiness.IsPending(reference.Target, inspectDependencies: false))
                {
                    return false;
                }
            }
            foreach (var reference in NestedAssetRefs())
            {
                if (AssetReadiness.IsPending(reference.Target, inspectDependencies: false))
                    return false;
            }
            return true;
        }
    }

    // a renderer's rank goes on to every picture and shader this material waits on, see AssetLoadOrder
    void ILoadRanked.OfferRank(double rank)
    {
        var members = _assetRefMembers ??= CollectAssetRefMembers();
        for (int i = 0; i < members.Length; i++)
        {
            if (GetSyncMember(members[i]) is IAssetRef reference)
                (reference.Target as ILoadRanked)?.OfferRank(rank);
        }
        foreach (var reference in NestedAssetRefs())
            (reference.Target as ILoadRanked)?.OfferRank(rank);
    }

    // asset refs nested in list elements like shader-uniform list textures, the member scan only sees direct fields
    // -xlinka
    protected virtual System.Collections.Generic.IEnumerable<IAssetRef> NestedAssetRefs()
    {
        yield break;
    }

    // what this material is still waiting on. only read by the one-shot log a renderer writes when a surface sits on
    // the loading skin way too long
    // never per frame -xlinka
    public string DescribePendingDependency()
    {
        if (Asset is { ShaderStillArriving: true })
            return "its shader is still compiling";
        var members = _assetRefMembers ??= CollectAssetRefMembers();
        for (int i = 0; i < members.Length; i++)
        {
            if (GetSyncMember(members[i]) is not IAssetRef reference)
                continue;

            var target = reference.Target;
            if (!AssetReadiness.IsPending(target, inspectDependencies: false))
                continue;

            string url = (target as IUrlAssetProvider)?.SourceUrl?.ToString() ?? "<no url>";
            string state = (target?.GenericAsset as Asset)?.LoadState.ToString() ?? "no asset yet";
            return $"{GetSyncMemberName(members[i])} -> {target?.GetType().Name ?? "null"} [{state}] {url}";
        }
        foreach (var reference in NestedAssetRefs())
        {
            var target = reference.Target;
            if (!AssetReadiness.IsPending(target, inspectDependencies: false))
                continue;
            string url = (target as IUrlAssetProvider)?.SourceUrl?.ToString() ?? "<no url>";
            string state = (target?.GenericAsset as Asset)?.LoadState.ToString() ?? "no asset yet";
            return $"list texture -> {target?.GetType().Name ?? "null"} [{state}] {url}";
        }
        return "nothing pending - the material asset itself has not been built";
    }

    private int[] CollectAssetRefMembers()
    {
        int count = 0;
        int total = SyncMemberCount;
        for (int i = 0; i < total; i++)
        {
            if (GetSyncMember(i) is IAssetRef)
                count++;
        }

        if (count == 0)
            return Array.Empty<int>();

        var indices = new int[count];
        int next = 0;
        for (int i = 0; i < total; i++)
        {
            if (GetSyncMember(i) is IAssetRef)
                indices[next++] = i;
        }
        return indices;
    }

    public virtual bool PrimaryColorIsTextured => this is ICommonMaterial common && common.MainTexture != null;

    public virtual bool TryGetPrimaryColor(out colorHDR color)
    {
        if (this is ICommonMaterial common)
        {
            color = common.Color;
            return true;
        }
        color = colorHDR.White;
        return false;
    }

    protected override void OnAssetCreated(MaterialAsset asset)
    {
        asset.SetMaterialType(MaterialType);
    }

    protected override void UpdateAsset(MaterialAsset asset)
    {
        Lumora.Core.Logging.Logger.Debug($"MaterialProvider.UpdateAsset: [{GetType().Name}] Updating material");
        asset.Clear();
        UpdateMaterial(asset);

        // the hook calls back when its apply ends and the surrounding update notifies every reference on return
        // answering that callback too sends each material change to every renderer twice -xlinka
        if (_assetUpdatedCallback == null)
        {
            _assetUpdatedCallback = () =>
            {
                if (!_applying)
                    AssetUpdated();
            };
        }
        Lumora.Core.Logging.Logger.Debug($"MaterialProvider.UpdateAsset: [{GetType().Name}] Calling ApplyChanges");
        _applying = true;
        try
        {
            asset.ApplyChanges(_assetUpdatedCallback);
        }
        finally
        {
            _applying = false;
        }

        // texture assigned before its hook has it on the GPU binds null
        // hooks re-drive on arrival, this is the backup, spaced over real updates cos the drain spins within one
        // frame -xlinka
        if (asset.HasTexturesStillArriving)
        {
            ArmTextureRetry(asset);
        }
        else
        {
            _textureRetryGap = MinTextureRetryGap;
            _texturesPendingSince = double.NaN;
            _slowTextureLogged = false;
        }
    }

    private const int MinTextureRetryGap = 2;
    private const int MaxTextureRetryGap = 64;
    private const double SlowTextureSeconds = 30.0;
    private int _textureRetryGap = MinTextureRetryGap;
    private bool _textureRetryArmed;
    private double _texturesPendingSince = double.NaN;
    private bool _slowTextureLogged;
    private Action? _retryTextures;

    private void ArmTextureRetry(MaterialAsset asset)
    {
        var world = World;
        if (world == null)
            return;

        double now = world.Time.TotalTime;
        if (double.IsNaN(_texturesPendingSince))
            _texturesPendingSince = now;
        else if (!_slowTextureLogged && now - _texturesPendingSince >= SlowTextureSeconds)
        {
            _slowTextureLogged = true;
            Lumora.Core.Logging.Logger.Warn(
                $"MaterialProvider: [{GetType().Name}] at '{Slot?.GetPath()}' has waited {SlowTextureSeconds:0} s "
              + $"for {asset.TexturesStillArriving} to reach the GPU; it draws the flat tint until then and keeps waiting.");
        }

        if (_textureRetryArmed)
            return;
        _textureRetryArmed = true;
        world.RunInUpdates(_textureRetryGap, _retryTextures ??= RetryTextures);
        _textureRetryGap = System.Math.Min(_textureRetryGap * 2, MaxTextureRetryGap);
    }

    private void RetryTextures()
    {
        _textureRetryArmed = false;
        if (IsDestroyed || Asset is not { HasTexturesStillArriving: true })
            return;
        MarkChangeDirty();
    }

    protected abstract void UpdateMaterial(MaterialAsset asset);

    protected override void OnAssetCleared()
    {
        _wearTold = false;
    }

    // wear a renderer read off this material when every reference was last notified
    private MaterialWear _toldWear;
    private bool _wearTold;

    protected override bool WearUnchanged()
    {
        if (Asset?.Wear is not { } wear)
        {
            _wearTold = false;
            return false;
        }
        if (_wearTold && wear == _toldWear)
            return true;
        _toldWear = wear;
        _wearTold = true;
        return false;
    }

    public void ForceUpdate()
    {
        MarkChangeDirty();
    }

    // nothing awake draws this material, its pictures sleep with it
    protected override void SleepInputs(bool asleep) => SleepPictureRefs(asleep, NestedAssetRefs());
}
