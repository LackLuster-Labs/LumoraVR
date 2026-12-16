// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Run Script Function with the target and name in one function value. synchronous, waiting functions fail
// ports line up by type since a function value gets made without knowing the port names in here, see FunctionFit - xlinka
[Node("Flow/Functions/Call Function Value", Capability.Events, Description = "Calls the function a function value points at, now, inside this flow, and carries on at next with what it gave back. Choosing a Function on the card hands it over and takes its inputs and outputs, + Input and + Output add them by hand. Their names may differ from the function's as long as the types come in the same order. The function must not wait. Leaves by failed when there is no such function, it takes or gives something else or its graph is not running yet, and the card says which. On this machine only.",
    Keywords = "call function value, call delegate, callback, higher order function, function as value, invoke, lambda")]
public sealed class CallFunctionValue : ScriptNode
{
}
