// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Host;

public enum SlotState
{
    // starts at StartAt once nothing stands in its way - xlinka
    Waiting,
    // needs a host token that isn't there yet - xlinka
    WaitingForKey,
    Opening,
    Running,
    // saving before a restart or a close, then closing - xlinka
    Saving,
    Closing,
    // closed on purpose or by its crash policy, stays closed - xlinka
    Closed,
}
