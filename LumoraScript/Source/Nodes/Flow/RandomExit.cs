// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Random Exit", Description = "Sends flow out by one of its exits picked at random, each as likely. Add or remove exits in the card's options.",
    Keywords = "random exit, random pick, random branch, chance, coin flip")]
[FormerName("PulseRandom")]
public sealed class RandomExit : FlowNode
{
    public override void Build(FlowBuilder f)
        => f.PickRandom(f.Outs("out", 2));
}
