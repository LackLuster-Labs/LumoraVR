// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Physics;

// the physics engine's side of building collider shapes off the main thread, every call from any thread
public interface IShapeBuildBackend
{
    // everything the bytes depend on, the engine build and the settings that change a shape. part of the cache key
    string Tag { get; }

    // the built shape as bytes Load takes, null when nothing collides
    byte[]? Build(ShapeBuildData data);

    // a ticket the main thread hands to a shape, 0 when the bytes are refused
    long Load(byte[] bytes);

    void Free(long ticket);
}
