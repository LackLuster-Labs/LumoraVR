// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Host;

// what the game says about a world it was asked to open - xlinka
public enum WorldPhase
{
    Opening,
    Running,
    // never got going, Problem says why - xlinka
    Failed,
    // was running and isn't any more - xlinka
    Gone,
}
