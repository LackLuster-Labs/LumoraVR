// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// count is taken when flow arrives, a child added or removed by the body shifts the ones after it. reversed it walks
// last to first so removing the child its on never moves the ones still to come -xlinka
[Node("Flow/Loops/For Each Child", Capability.WorldRead, Description = "Runs the body once for each child of slot, in order, with the child and its index, then completed; with reverse on, last child first, so the body can remove the child it's on.",
    Keywords = "children, iterate children, loop children, foreach slot, each child, backwards")]
public sealed class ForEachChild : FlowNode
{
    public override void Build(FlowBuilder f)
    {
        f.Each(EachSource.Children, f.Input<Slot>("slot"), f.Input("reverse", false), f.Out("body"), f.Output<Slot>("child"),
            f.Output<int>("index"), f.Out("completed"));
        f.TurnsWait();
    }
}
