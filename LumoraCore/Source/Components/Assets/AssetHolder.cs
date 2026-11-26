// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components.Assets;

// provider frees its asset on last reference so holding it here skips the rebuild -xlinka
[ComponentCategory("Assets")]
[ComponentGenericTypes(typeof(MaterialAsset), typeof(TextureAsset), typeof(CubemapAsset), typeof(AudioClip), typeof(MeshDataAsset))]
public sealed class AssetHolder<A> : Component where A : Asset
{
    public readonly AssetRef<A> Asset;

    public AssetHolder()
    {
        Asset = new AssetRef<A>(this);
    }
}
