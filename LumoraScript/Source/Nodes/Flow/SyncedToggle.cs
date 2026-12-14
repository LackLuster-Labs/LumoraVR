// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// use it behind an event one user sets off, an event every machine runs would flip it once per machine -xlinka
[Node("Flow/Toggle", Description = "Sends flow to on and off by turns, on first, the turn shared by every machine and saved with the object. For an event one person sets off, such as On Pressed; for one every machine runs, Local Toggle.",
    Keywords = "alternate, switch, on off, every other, synced toggle, shared toggle, flip flop, door")]
public sealed class SyncedToggle : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Toggle(f.Out("on"), f.Out("off"), f.Output<bool>("state"), shared: true);
}
