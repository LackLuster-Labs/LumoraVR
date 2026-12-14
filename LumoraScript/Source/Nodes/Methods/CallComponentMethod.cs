// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// ports per "sig" like a Function's, what the method takes then what it gives back as result. the host finds the
// method by name with exactly those types and judges every write it makes as this graph -xlinka
[Node("World/Components/Call Method", Capability.WorldWrite, Description = "Calls one of a component's methods by name with typed arguments, result is what it gives back. Set its ports to the method's, a method card dragged out sets them for you.",
    Keywords = "invoke, run function, call function, press button, inspector button, trigger, regenerate, rebake, rebuild, method result")]
public sealed class CallComponentMethod : ScriptNode
{
}
