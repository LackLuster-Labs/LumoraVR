// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Contacts/On Trigger Stay", Description = "Each time the colliders of the object bound as its source, else the one the nodes stand on, are looked into, about twenty times a second, once for everything that was already inside and still is. A person's comes to their own machine, anything else to the host's, all of it to the wearer's for something of their own they wear; Every Machine runs it on every machine that sees it.",
    Keywords = "trigger, overlap, zone, area, volume, region, inside")]
[SourcedEvent]
public sealed class OnTriggerStay : EventNode<TriggerStaying>
{
    public static bool Fires(ScriptContext ctx, bool everyMachine = false) => ScriptEventRules.Touches(ctx, everyMachine);
}
