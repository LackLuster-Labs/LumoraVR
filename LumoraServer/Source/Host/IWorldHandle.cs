// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Host;

// one opened world as the host sees it. main thread only - xlinka
public interface IWorldHandle
{
    WorldPhase Phase { get; }
    string? Problem { get; }
    // people in it, never the server itself - xlinka
    int People { get; }
    bool ClosedByHost { get; }
    // a failure trying again won't fix, like a group the owner doesn't run - xlinka
    bool CantRetry { get; }

    // per frame upkeep: away kicks, roles for new arrivals, save progress - xlinka
    void Tick(double now);

    // onlyIfChanged = an autosave, a world nobody touched since its last save comes back Synced at once - xlinka
    SaveJob Save(double now, bool onlyIfChanged);

    void Close();
}
