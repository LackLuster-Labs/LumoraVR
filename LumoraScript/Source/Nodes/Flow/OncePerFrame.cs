// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// a graph swap keeps the clock
[Node("Flow/Timing/Once Per Frame", Description = "Lets the first flow to arrive in a frame through to next; any more that frame end here.",
    Keywords = "one per frame, once a frame, per frame, debounce, throttle")]
public sealed class OncePerFrame : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.OncePerFrame(f.Out("next"));
}
