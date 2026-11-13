// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// lowered to globals the host reads. flow-free values refresh a few times a second
// a value that only exists inside a flow is captured at the end of that flow -xlinka
[Node("Debug/Display", Description = "Shows a value on its card while the graph is open.",
    Keywords = "show value, watch value, inspect, debug value, print value, readout")]
public sealed class Display<T> : ScriptNode
{
}
