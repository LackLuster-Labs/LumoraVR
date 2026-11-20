// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Security;

// each machine checks seals for itself, nothing here is synced
public enum SealState
{
    Unsigned,
    Checking,
    Verified,
    // signature fails against the owner's keys, or the seal is malformed
    Broken,
}
