// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Eating/On Eating", Description = "Someone is partway through a bite of the Edible bound as its source, else the one the nodes stand on: who, which bite counting from zero, and how far into it from 0 to 1. Each frame the bite moves, on every machine.",
    Keywords = "consume, drink, bite, food, consumable")]
[SourcedEvent]
public sealed class OnEating : EventNode<EatingEdible>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);

    public static void Listen(EventHearing<EatingEdible> hearing)
    {
        if (hearing.Slot?.GetComponent<Edible>() is not { IsDestroyed: false } edible)
            return;
        Action<Edible, User?, int, float> heard = (_, user, bite, progress) => hearing.Raise(new EatingEdible(user, bite, progress));
        edible.Eating += heard;
        hearing.Until(() => edible.Eating -= heard);
    }
}
