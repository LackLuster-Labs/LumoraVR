// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Management;

public interface IWorldManagerHook
{
    WorldManager Owner { get; }

    void Initialize(WorldManager owner, object sceneRoot);
    void Destroy();
}
