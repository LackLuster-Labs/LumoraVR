// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Files;
using Lumora.Core.Localization;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Volume Textures")]
public sealed class StoredVolumeTexture : StaticAssetProvider<VolumeTextureAsset>, ICustomInspectorUI
{
    // mips for far or small sampling, a seventh more memory on both sides
    public readonly Sync<bool> GenerateMipmaps;

    public StoredVolumeTexture()
    {
        GenerateMipmaps = new Sync<bool>(this, false);
    }

    protected override IAssetVariantDescriptor? GetVariantDescriptor() => new VolumeTextureVariantDescriptor(GenerateMipmaps.Value);

    // every peer loads this as soon as it sees it so a file: or web address here would read that peers disk or call a
    // strangers server. fuck that
    protected override Uri ProcessURL(Uri assetURL)
        => StoredFiles.IsStoreAddress(assetURL) ? base.ProcessURL(assetURL) : null!;

    public void BuildInspectorBody(UIBuilder ui) => VolumeTextureStats.Build(ui, Asset, URL.Value == null
        ? "Inspector.VolumeTexture.NoFile".AsLocale("no file")
        : LoadFailure is { } failure ? failure : "Inspector.VolumeTexture.Loading".AsLocale("not loaded yet"));
}
