// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Run Script Function with the target and name carried in one function value, so a function can be handed around,
// stored and passed into another function then called. synchronous, waiting functions fail - xlinka
[Node("Flow/Functions/Call Function Value", Capability.Events, Description = "Calls the function a function value points at, now, inside this flow, and carries on at next with what it gave back. Type its inputs and outputs in Ports to match that function, or drop wires on this title to add them, and that function must not wait. Leaves by failed when there is no such function, its ports differ or its graph is not running yet. On this machine only.",
    Keywords = "call function value, call delegate, callback, higher order function, function as value, invoke, lambda")]
public sealed class CallFunctionValue : ScriptNode
{
}
