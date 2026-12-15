// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Social;

public enum JoinAskPhase
{
    None,
    Asked,
    // asked over a minute ago, no answer yet
    Waiting,
    // refused, ignored or asked too often, all shown the same
    Failed,
    Invited,
}
