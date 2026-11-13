// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// set and reset always run their exit, changed or not, so onSet fires on every set
// state is readable anywhere, drives too. a graph swap keeps it. Latch (SyncedLatch) is the shared one -xlinka
[Node("Flow/Local Latch", Description = "Holds a bool this machine alone keeps, false at the start. Flow into set makes it true and runs onSet; flow into reset makes it false and runs onReset. state reads it anywhere.",
    Keywords = "latch, set reset, flip flop, flipflop, sr latch, remember, hold, bool latch, switch, per machine, local latch")]
public sealed class Latch : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Latch(f.In("set"), f.In("reset"), f.Out("onSet"), f.Out("onReset"), f.Output<bool>("state"));
}
