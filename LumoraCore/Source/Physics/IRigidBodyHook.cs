// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Physics;

// calls that skip the hook queue. object moved runs on the world thread every move so it only takes a note
// object about to be read like a grab, the last physics step goes in right away
public interface IRigidBodyHook
{
    void SlotMoved();

    void WritePoseNow();

    // first time its held by its physics or gets a simulation space, the hook asks about neither before this
    void ExtrasCame() { }

    void SlotMovedWithSpace() => SlotMoved();

    // the slot it simulates in moved and not its parent, so whats on screen has to go along
    void SpaceMoved() { }

    // where its drawn this frame, between two physics steps or on its way to the last pose another machine sent
    bool TryShownPose(out Lumora.Core.Math.float3 position, out Lumora.Core.Math.floatQ rotation)
    {
        position = default;
        rotation = default;
        return false;
    }
}
