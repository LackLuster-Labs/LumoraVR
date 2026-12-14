// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

// Identical settings generate identical texels on every peer off the world thread; newest result wins. SaveAsFile stores them as a synced asset.
public abstract class ProceduralVolumeTexture : DynamicAssetProvider<VolumeTextureAsset>, ICustomInspectorUI
{
    // mips for far or small sampling, a seventh more memory on both sides
    public readonly Sync<bool> GenerateMipmaps;

    private object? _builtFor;
    private int _generation;

    protected ProceduralVolumeTexture()
    {
        GenerateMipmaps = new Sync<bool>(this, false);
    }

    public bool IsBuilding { get; private set; }

    // world thread, read the settings into the returned build. key identifies the inputs so the same settings build
    // once, null build empties the volume
    protected abstract Func<Task<VolumeTexels?>>? PrepareBuild(out object key, out bool srgb);

    protected override void OnAssetCreated(VolumeTextureAsset asset) { }

    protected override void OnAssetCleared()
    {
        _builtFor = null;
        Interlocked.Increment(ref _generation);
        IsBuilding = false;
    }

    protected override void UpdateAsset(VolumeTextureAsset asset)
    {
        var build = PrepareBuild(out var key, out bool srgb);
        bool mips = GenerateMipmaps.Value;
        var builtFor = (key, mips);
        if (Equals(builtFor, _builtFor))
            return;
        _builtFor = builtFor;
        int generation = Interlocked.Increment(ref _generation);
        if (build == null)
        {
            IsBuilding = false;
            if (asset.Texels != null)
                asset.SetTexels(null);
            return;
        }
        IsBuilding = true;
        _ = BuildAsync(asset, build, mips, srgb, generation);
    }

    private async Task BuildAsync(VolumeTextureAsset asset, Func<Task<VolumeTexels?>> build, bool mips, bool srgb, int generation)
    {
        VolumeTexels? texels = null;
        try
        {
            texels = await Task.Run(async () =>
            {
                var made = await build().ConfigureAwait(false);
                return made != null && mips ? made.WithMips() : made;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"{GetType().Name}: could not build the volume: {ex.Message}");
        }
        var world = World;
        if (world == null)
            return;
        world.RunSynchronously(() =>
        {
            if (IsDestroyed || generation != Volatile.Read(ref _generation) || !ReferenceEquals(Asset, asset))
                return;
            IsBuilding = false;
            asset.SetTexels(texels, srgb);
            AssetUpdated();
        });
    }

    // encoded into the store of the machine that pressed it, the stored texture then replaces every reference
    [SyncMethod]
    [InspectorOnly]
    public void SaveAsFile()
    {
        var texels = Asset?.Texels;
        var db = Engine.Current?.LocalDB;
        var world = World;
        if (texels == null || db == null || world == null)
            return;
        bool srgb = Asset!.SRgb;
        bool mips = GenerateMipmaps.Value;
        var slot = Slot;
        _ = Task.Run(async () =>
        {
            Uri? url;
            try
            {
                url = await VolumeTextureFile.SaveAsync(db, texels.WithoutMips(), srgb).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"{GetType().Name}: could not save the volume: {ex.Message}");
                return;
            }
            if (url == null)
                return;
            world.RunSynchronously(() =>
            {
                if (IsDestroyed || slot.IsDestroyed)
                    return;
                var stored = slot.AttachComponent<StoredVolumeTexture>();
                stored.URL.Value = url;
                stored.GenerateMipmaps.Value = mips;
                foreach (var reference in References.ToArray())
                    reference.Target = stored;
            });
        });
    }

    public virtual void BuildInspectorBody(UIBuilder ui) => VolumeTextureStats.Build(ui, Asset, IsBuilding
        ? "Inspector.VolumeTexture.Building".AsLocale("building")
        : "Inspector.VolumeTexture.Empty".AsLocale("nothing to build from"));
}
