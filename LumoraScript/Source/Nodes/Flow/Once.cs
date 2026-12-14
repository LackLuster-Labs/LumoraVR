// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// a restarted script re-arms, a graph swap remembers while this node is still in it
// "in" keeps its name so graphs saved before the reset port still open. Once (SyncedOnce) is the shared one -xlinka
[Node("Flow/Local Once", Description = "Lets flow through the first time it arrives on this machine; after that the chain ends here. Flow into reset lets the next arrival through again.",
    Keywords = "first time, only once, one time, single, reset, re-arm, rearm, per machine, local once")]
public sealed class Once : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Once(f.In("in"), f.In("reset"), f.Out("next"));
}
