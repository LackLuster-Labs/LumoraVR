// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// count is taken on entry, adding to the list in the body doesn't stretch the loop
[Node("Flow/Loops/For Each Item", Description = "Runs the body once per item of a list, first to last, with the item and its index, then completed; with reverse on, last to first.",
    Keywords = "foreach, loop list, iterate list, each element, array loop, backwards")]
public sealed class ForEachItem<T> : FlowNode
{
    public override void Build(FlowBuilder f)
    {
        f.ListEach(f.Input<ScriptList<T>>("list"), f.Input("reverse", false), f.Out("body"), f.Output<T>("item"), f.Output<int>("index"),
            f.Out("completed"));
        f.TurnsWait();
    }
}
