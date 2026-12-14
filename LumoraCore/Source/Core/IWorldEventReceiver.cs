// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

public interface IWorldEventReceiver
{
    bool HasEventHandler(World.WorldEvent eventType);

    void OnUserJoined(User user);

    void OnUserLeft(User user);

    void OnFocusChanged(World.WorldFocus focus);

    void OnWorldDestroy();

    // fires once the root has a head node. OnUserJoined only means the user record exists
    void OnUserSpawn(User user);

    // only after the save actually reached disk, with its path
    void OnWorldSaved(string path);
}
