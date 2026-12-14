// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Security;

public enum SealVerdict
{
    Allowed,
    // caller owns every blocking seal but one is still being checked
    Pending,
    Refused,
}
