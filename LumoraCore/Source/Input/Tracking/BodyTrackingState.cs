// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public enum BodyTrackingState
{
    Off,
    WaitingForVR,
    Unsupported,
    WaitingForTrackers,
    Tracking,
    Error,
}
