// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// stripped when the graph is lowered, costs nothing at runtime -xlinka
[Node("Graph/Wires/Flow Relay", Description = "A point on a flow wire: flow in by \"in\" leaves by \"next\", which runs one node like any exit.",
    Keywords = "reroute, knot, wire point, pass through, flow wire")]
public sealed class FlowRelay : ScriptNode
{
}
