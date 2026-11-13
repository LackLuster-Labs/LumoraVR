// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// a graph swap keeps its turn. Toggle (SyncedToggle) is the shared one
[Node("Flow/Local Toggle", Description = "Sends flow to on and off by turns, on first, each machine keeping its own turn. state is true after on ran.",
    Keywords = "alternate, switch, on off, every other, per machine, local toggle")]
public sealed class Toggle : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Toggle(f.Out("on"), f.Out("off"), f.Output<bool>("state"));
}
