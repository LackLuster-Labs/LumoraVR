// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Contacts/On Person Stay", Description = "Each time the colliders are looked into, about twenty times a second, once for every person who was already touching them, as On Person Enter means it, and still is. Runs on that person's own machine, or on the wearer's for something of their own they wear; Every Machine runs it on every machine that sees it.",
    Keywords = "player, zone, area, standing in, body")]
[SourcedEvent]
public sealed class OnPersonStay : EventNode<PersonStaying>
{
    public static bool Fires(ScriptContext ctx, bool everyMachine = false) => ScriptEventRules.Touches(ctx, everyMachine);
}
