// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// destroying the watched slot removes each child first, and each removal fires -xlinka
[Node("World/Slots/Events/On Child Removed", Description = "A slot left the one bound as its source, else the one the nodes stand on: moved elsewhere, or destroyed.",
    Keywords = "child, unparented, removed")]
[SourcedEvent]
public sealed class OnChildRemoved : EventNode<ChildRemoved>
{
    public static void Listen(EventHearing<ChildRemoved> hearing)
    {
        if (hearing.Slot is not { IsDestroyed: false } slot)
            return;
        Action<Slot, Slot> removed = (_, child) =>
        {
            if (!child.IsLocalElement)
                hearing.Raise(new ChildRemoved(child.IsDestroyed ? null : child, child.Name.Value ?? string.Empty));
        };
        slot.OnChildRemoved += removed;
        hearing.Until(() => slot.OnChildRemoved -= removed);
    }
}
