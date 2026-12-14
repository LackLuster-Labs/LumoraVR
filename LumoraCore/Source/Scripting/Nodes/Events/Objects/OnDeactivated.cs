// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// runs even though the nodes are already off, the last thing they get before they come back on -xlinka
[Node("Flow/Lifetime/On Deactivated", Description = "When this node's slot goes off, on each machine: its object, or anything above it, switched off. It still runs; the other events wait until it is back on. Only Host keeps it to the host.",
    Keywords = "disabled, hidden, switched off, turned off, became inactive, hide, only host")]
public sealed class OnDeactivated : EventNode<ObjectDeactivated>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);
}
