// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// per-machine count in a global that machine reads
// the card on every machine lists whose machine it ran on with each count -xlinka
[Node("Debug/Pulse", Description = "Counts the times flow passes through it, and carries on to \"next\". Its card says whose machine it ran on and how often, the same on every machine.",
    Keywords = "counter, count runs, hits, how many times, debug")]
public sealed class Pulse : ScriptNode
{
}
