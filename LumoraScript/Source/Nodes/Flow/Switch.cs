// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Switch", Description = "Sends flow out by the exit index picks, case0 for 0; an index with no exit ends the flow here. Add or remove exits in the card's options.",
    Keywords = "multiplex, demultiplex, by index, case, choose exit, select flow, flow by number")]
public sealed class Switch : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.Switch(f.Input<int>("index"), f.Outs("case", 4));
}
