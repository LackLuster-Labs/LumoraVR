// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// named by "function", ports per "sig" which is FunctionSignature, have to match. this machines copy only
// next runs at once, the Function runs in the other scripts turn. returned runs as a separate call -xlinka
[Node("Flow/Functions/Call Script Function", Capability.Events, Description = "Calls a named function on another script. Pick it under the card's dots and its target, name, inputs and outputs are filled in.")]
public sealed class CallScriptFunction : ScriptNode
{
}
