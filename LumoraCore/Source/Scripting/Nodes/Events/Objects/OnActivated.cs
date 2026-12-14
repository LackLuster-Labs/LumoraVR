// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Lifetime/On Activated", Description = "When this node's slot comes back on, on each machine: its object, or anything above it, switched on. Not as the nodes first start. Only Host keeps it to the host.",
    Keywords = "enabled, shown, switched on, turned on, became active, show, only host")]
public sealed class OnActivated : EventNode<ObjectActivated>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);
}
