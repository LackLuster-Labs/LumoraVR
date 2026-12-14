// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Timing/Delay Frames", Description = "Runs then that many frames later (the next frame for 1 or less) as a call of its own, so the rest of a Sequence carries on at once. What the flow had before the wait crosses it.",
    Keywords = "delay updates, wait frames, next frame, frames later, delay n frames, skip frames")]
public sealed class DelayFrames : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.DelayFrames(f.Input("frames", 1), f.Out("then"));
}
