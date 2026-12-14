// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Physics;

// a collider hook that can put its body where the slot is right now, for a cast made before the hooks run
public interface IColliderPlacementHook
{
    // pose only, world thread. anything needing a rebuild waits for the next apply
    void PlaceForQueries();
}
