// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Once", Description = "Lets flow through the first time it arrives on any machine, kept with the object and saved with it; after that the chain ends here. Flow into reset lets the next arrival through again.",
    Keywords = "first time, only once, one time, single, reset, re-arm, rearm, synced once, shared once, first press")]
public sealed class SyncedOnce : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Once(f.In("in"), f.In("reset"), f.Out("next"), shared: true);
}
