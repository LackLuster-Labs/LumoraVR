// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// typed by what feeds it, stripped when the graph is lowered so it costs nothing at runtime -xlinka
[Node("Graph/Wires/Value Relay", Description = "A point on a wire: \"result\" is \"value\", for as many inputs as are wired to it.",
    Keywords = "reroute, knot, wire point, pass through")]
public sealed class Relay<T> : ScriptNode
{
}
