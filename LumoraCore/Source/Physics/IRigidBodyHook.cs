// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Physics;

// calls that skip the hook queue. object moved runs on the world thread every move so it only takes a note
// object about to be read like a grab, the last physics step goes in right away
public interface IRigidBodyHook
{
    void SlotMoved();

    void WritePoseNow();
}
