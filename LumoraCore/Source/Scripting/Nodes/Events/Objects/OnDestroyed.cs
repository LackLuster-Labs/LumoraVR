// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// a script on the object itself stops with it, this is for watching something else -xlinka
[Node("World/Slots/Events/On Destroyed", Description = "The object bound as its source, else the one the nodes stand on, was deleted: destroyed, or put away where an undo can bring it back.",
    Keywords = "destroyed, deleted, removed")]
[SourcedEvent]
public sealed class OnDestroyed : EventNode<SlotDestroyed>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);

}
