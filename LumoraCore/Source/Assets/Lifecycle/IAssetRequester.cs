// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public interface IAssetRequester
{
    void AssignAsset(Asset asset);

    void AssetLoadStateUpdated(Asset asset);
}
