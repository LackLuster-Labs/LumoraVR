// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// new slot joins its parent before its local flag is known, cheers, so an arrival is judged when the call runs -xlinka
[Node("World/Slots/Events/On Child Added", Description = "A slot came directly under the one bound as its source, else the one the nodes stand on: made there, or moved there from elsewhere.",
    Keywords = "child, parented, new child")]
[SourcedEvent]
public sealed class OnChildAdded : EventNode<ChildAdded>
{
    public static void Listen(EventHearing<ChildAdded> hearing)
    {
        if (hearing.Slot is not { IsDestroyed: false } slot)
            return;
        Action<Slot, Slot> added = (_, child) => hearing.Raise(()
            => !child.IsLocalElement ? new ChildAdded(child.IsDestroyed ? null : child) : null);
        slot.OnChildAdded += added;
        hearing.Until(() => slot.OnChildAdded -= added);
    }

}
