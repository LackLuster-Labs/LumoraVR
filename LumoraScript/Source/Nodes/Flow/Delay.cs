// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Timing/Delay", Description = "Runs then after seconds (0 is the next frame) as a call of its own, so the rest of a Sequence carries on at once. What the flow had before the wait, event data and action outputs, crosses it with each flow its own; Stored Values are read as they are then.",
    Keywords = "wait, timer, after, later, sleep, pause, seconds, next frame")]
public sealed class Delay : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Delay(f.Input<float>("seconds"), f.Out("then"));
}
