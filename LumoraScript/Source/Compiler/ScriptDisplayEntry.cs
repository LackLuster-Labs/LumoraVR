// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Display or Pulse node, read through the stored variable with the same node id. CountsRuns = a Pulses run count, not
// a shown value
// Export = function computing a flow-free Display. Captured = a value a flows call leaves behind. neither means it
// never has a value
public sealed record ScriptDisplayEntry(string NodeId, bool CountsRuns, string? Export, bool Captured)
{
    public bool Refreshed => Export != null;
}
