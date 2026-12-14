// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// four exits by default. one with no wait in its steps runs like a Sequence
[Node("Flow/Waiting Sequence", Description = "Runs each chain to its end, its Delays and awaits included, before starting the next. A loop or another Waiting Sequence around it waits for the last step too.",
    Keywords = "await each step, one after another, wait for each, in turn, steps that wait")]
public sealed class WaitingSequence : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.WaitingSequence(f.Outs("out", 4));
}
