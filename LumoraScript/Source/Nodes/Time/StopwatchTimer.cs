// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// every input runs its own exit whatever state it was in. kept with the node on the session clock so a graph swap, a
// late joiner and a save all see the one stopwatch
[Node("Time/Stopwatch", Description = "Times on the session clock, the same on every machine and saved with the object: start runs it, stop holds it, reset puts it back to 0. time is the seconds it has run; running says whether it runs now.",
    Keywords = "timer, elapsed, time since, measure time, chronometer, lap")]
public sealed class StopwatchTimer : FlowNode
{
    public override void Build(FlowBuilder f)
    {
        f.Stopwatch(f.In("start"), f.In("stop"), f.In("reset"), f.Out("onStart"), f.Out("onStop"), f.Out("onReset"),
            f.Output<float>("time"), f.Output<bool>("running"));
        f.Shares();
    }
}
