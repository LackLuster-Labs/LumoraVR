// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Contacts/On Person Enter", Description = "A person's body came to touch the colliders of the object bound as its source, else the one the nodes stand on. Runs on that person's own machine, or on the wearer's for something of their own they wear; Every Machine runs it on every machine that sees it.",
    Keywords = "player, zone, area, step on, walk into, body")]
[SourcedEvent]
public sealed class OnPersonEnter : EventNode<PersonEntered>
{
    public static bool Fires(ScriptContext ctx, bool everyMachine = false) => ScriptEventRules.Touches(ctx, everyMachine);
}
