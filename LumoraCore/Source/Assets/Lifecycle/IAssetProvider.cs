// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;

namespace Lumora.Core.Assets;

public interface IAssetProvider : IWorldElement
{
    IAsset GenericAsset { get; }

    bool IsAssetAvailable { get; }

    int AssetReferenceCount { get; }

    IEnumerable<IAssetRef> References { get; }

    void ReferenceSet(IAssetRef reference);

    void ReferenceFreed(IAssetRef reference);

    void RegisterUpdateListener(IAssetRef reference);

    void UnregisterUpdateListener(IAssetRef reference);

    // wearer = a reference that draws the asset as is, only told when what it draws with changes not on value changes
    // inside it
    // anything that copies the asset or writes onto it must not be a wearer -xlinka
    void SetWearer(IAssetRef reference, bool wearer);

    // dormant = held by something nobody on this machine can see, see DormantDraw. local only, never synced
    void SetDormant(IAssetRef reference, bool dormant);

    // every reference left is dormant, a url provider has let its file go by now
    bool IsAsleep { get; }

    void SendAssetCreated();

    void SendAssetUpdated();

    // re-notify references, the BACKING changed under an asset already reported loaded
    // load-complete fires when the DATA is ready and the GPU upload lands after it. see TextureAssetHook -xlinka
    void NotifyAssetUpdated();

    void SendAssetRemoved();
}

// covariant in A so render textures bind into any TextureAsset slot. A must stay output-only here -xlinka
public interface IAssetProvider<out A> : IAssetProvider where A : Asset
{
    A Asset { get; }
}

public interface IAssetRef
{
    IAssetProvider Target { get; set; }

    void AssetUpdated();
}
