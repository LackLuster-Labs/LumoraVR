// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Latch", Description = "Holds a bool every machine shares, saved with the object, false at the start. Flow into set makes it true and runs onSet; flow into reset makes it false and runs onReset. state reads it anywhere.",
    Keywords = "latch, set reset, flip flop, flipflop, sr latch, remember, hold, bool latch, switch, synced latch, shared latch")]
public sealed class SyncedLatch : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Latch(f.In("set"), f.In("reset"), f.Out("onSet"), f.Out("onReset"), f.Output<bool>("state"), shared: true);
}
