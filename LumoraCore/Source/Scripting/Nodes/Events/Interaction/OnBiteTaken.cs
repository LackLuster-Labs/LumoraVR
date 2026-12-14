// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Eating/On Bite Taken", Description = "Someone finished a bite of the Edible bound as its source, else the one the nodes stand on: who, and which bite counting from zero. On every machine.",
    Keywords = "consume, consumed, stage consumed, bite, food, consumable")]
[SourcedEvent]
public sealed class OnBiteTaken : EventNode<EdibleBite>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);

    public static void Listen(EventHearing<EdibleBite> hearing)
    {
        if (hearing.Slot?.GetComponent<Edible>() is not { IsDestroyed: false } edible)
            return;
        Action<Edible, User?, int> heard = (_, user, bite) => hearing.Raise(new EdibleBite(user, bite));
        edible.BiteTaken += heard;
        hearing.Until(() => edible.BiteTaken -= heard);
    }
}
