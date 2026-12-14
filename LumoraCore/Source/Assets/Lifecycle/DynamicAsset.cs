// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

public abstract class DynamicAsset : Asset
{
    public override int ActiveRequestCount => 0;

    public override void Unload()
    {
    }
}
