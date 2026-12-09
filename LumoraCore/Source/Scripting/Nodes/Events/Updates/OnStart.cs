// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// something loaded while switched off starts when it is first shown
// a live graph swap or a regroup does not start it again
[Node("Flow/Lifetime/On Start", Description = "Once in this node's life on each machine, a late joiner's too, as its nodes first run. Hiding and showing the object does not start it again; On Activated is that. Only Host keeps it to the host.",
    Keywords = "init, initialize, on load, first, only host")]
public sealed class OnStart : EventNode<ScriptStarted>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = false) => ScriptEventRules.HostIfAsked(ctx, onlyHost);
}
