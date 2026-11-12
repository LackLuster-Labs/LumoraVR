// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public enum NodeKind : byte
{
    Value,
    Read,
    Action,
    Event,
    Flow,

    // compilers own nodes, lower to globals or straight reads, never host calls
    StoredVariable,
    WriteVariable,
    Display,
    Pulse,
    Constant,

    Await,

    // value computed from node memory plus inputs, shape lowered by the compiler
    Memory,

    // holds a field at a value computed every frame on every machine running the script
    Drive,

    // wire point, data or flow, the compiler reads straight through and never lowers it
    Relay,

    Function,
    Return,
    CallFunction,
    EvaluateFunction
}
