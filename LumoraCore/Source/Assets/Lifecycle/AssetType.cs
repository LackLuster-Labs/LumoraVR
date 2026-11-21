// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public enum AssetType
{
    Static = 0,

    Dynamic = 1
}

public enum AssetLoadState
{
    Created = 0,

    LoadStarted = 1,

    PartiallyLoaded = 2,

    FullyLoaded = 3,

    Failed = 4,

    Unloaded = 5
}
