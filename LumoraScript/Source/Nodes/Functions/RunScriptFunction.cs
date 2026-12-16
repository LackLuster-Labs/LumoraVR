// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Invoke on this machine synchronously under the target script's group, returning outputs before next. Functions that wait cannot answer in this call and fail. - xlinka
[Node("Flow/Functions/Run Script Function", Capability.Events, Description = "Runs a named function on another script now, inside this flow, and carries on at next with what it gave back. Pick the Function under the card's dots and its target, name, inputs and outputs are filled in. The function must not wait. On this machine only.",
    Keywords = "call script now, synchronous call, call other script, run function on target, invoke script function, return value")]
public sealed class RunScriptFunction : ScriptNode
{
}
