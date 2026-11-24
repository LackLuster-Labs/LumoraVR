// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

public interface IPlayerColliderSource
{
    bool IsDestroyed { get; }

    void Contribute(DynamicBoneManager manager);
}
