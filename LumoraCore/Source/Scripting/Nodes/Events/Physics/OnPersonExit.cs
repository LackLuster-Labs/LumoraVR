// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Contacts/On Person Exit", Description = "A person who was touching the colliders, as On Person Enter means it, no longer is, or left the world while they were. Runs on that person's own machine, or on the wearer's for something of their own they wear; Every Machine runs it on every machine that sees it.",
    Keywords = "player, zone, area, step off, walk out, body")]
[SourcedEvent]
public sealed class OnPersonExit : EventNode<PersonExited>
{
    public static bool Fires(ScriptContext ctx, bool everyMachine = false) => ScriptEventRules.Touches(ctx, everyMachine);
}
