// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Server.Config;

namespace Lumora.Server.Host;

// where worlds really come from. the game's own in the server, a fake one in tests - xlinka
public interface IWorldBackend
{
    // main thread. never throws, a world that can't open comes back Failed - xlinka
    IWorldHandle Open(WorldEntry entry, ServerConfig config, double now);

    // a reloaded config for worlds already up: roles, bans, features, kick rules - xlinka
    void Reconfigure(IWorldHandle handle, WorldEntry entry, ServerConfig config);
}
