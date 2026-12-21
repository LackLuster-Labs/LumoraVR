// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Identity;

public enum KeyState
{
    // no key file and no LUMORA_HOST_KEY, nothing can be hosted - xlinka
    NoKey,
    SigningIn,
    Ready,
    // the service couldn't be reached or the key is live on another machine, trying again - xlinka
    Retrying,
    // the key or its owner was refused, nothing changes that from here - xlinka
    Refused,
    // the owner may not host right now (support lapsed, email, sanction). worlds close, the key is tried again now and
    // then, and they come back when it's accepted - xlinka
    Ineligible,
}
