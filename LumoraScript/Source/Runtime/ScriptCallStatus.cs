// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public enum ScriptCallStatus : byte
{
    Ok,

    // stopped at a trap, bad operation, a cap or a nodes C# throwing
    // writes before it stay made, no rollback
    Trap,

    OutOfFuel,

    NoSuchEvent,

    OutOfTime
}
