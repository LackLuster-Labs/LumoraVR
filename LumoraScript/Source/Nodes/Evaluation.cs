// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Compiler/runtime caching relies on an accurate declaration of what a node reads and when its result can change. - xlinka
public enum Evaluation : byte
{
    // same inputs same outputs, reads nothing else. every ValueNode
    Pure,

    // reads something that can't change while the script runs, like the script's own slot
    Fixed,

    // stable until a slot or component comes, goes or moves, children reorder, or a name or tag changes
    Tree,

    Field,

    // default for an undeclared ReadNode
    Changing,

    // starts a flow. every EventNode
    Event,

    // changes something when flow arrives. every ActionNode
    Action,

    // lowered by the compiler from its shape, flow, memory, drives, awaits, variables, functions
    Shaped,

    // Changing but read once per flow, the first read fixes what later steps see until the flow waits
    // a loop turn rereads it unless it was read before the loop. reads outside a flow like Display or drive are live
    // say a physics cast, what a flow hit stays what it hit -xlinka
    Held,
}
