// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Eating/On Eaten", Description = "Someone took the last bite of the Edible bound as its source, else the one the nodes stand on. On every machine.",
    Keywords = "consume, fully consumed, finished, food, consumable")]
[SourcedEvent]
public sealed class OnEaten : EventNode<EdibleEaten>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);

    public static void Listen(EventHearing<EdibleEaten> hearing)
    {
        if (hearing.Slot?.GetComponent<Edible>() is not { IsDestroyed: false } edible)
            return;
        Action<Edible, User?> heard = (_, user) => hearing.Raise(new EdibleEaten(user));
        edible.Eaten += heard;
        hearing.Until(() => edible.Eaten -= heard);
    }
}
