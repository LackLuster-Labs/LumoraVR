// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Contacts/On Trigger Exit", Description = "A collider that was inside, as On Trigger Enter means it, left. A person's comes to their own machine, anything else to the host's, all of it to the wearer's for something of their own they wear; Every Machine runs it on every machine that sees it.",
    Keywords = "trigger, overlap, zone, area, volume, region, leave")]
[SourcedEvent]
public sealed class OnTriggerExit : EventNode<TriggerExited>
{
    public static bool Fires(ScriptContext ctx, bool everyMachine = false) => ScriptEventRules.Touches(ctx, everyMachine);
}
