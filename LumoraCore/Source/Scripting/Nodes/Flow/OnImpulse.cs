// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Impulses/On Impulse", Description = "Runs when a Send Impulse with this tag is sent to a slot this node stands under, inside that sender's flow, on its machine. user is the person behind the sending flow.",
    Keywords = "dynamic impulse receiver, receive, listen for tag, on signal, on message, event bus")]
[WaitedOn]
public sealed class OnImpulse : EventNode<ImpulseReceived>
{
    public static bool Fires(ScriptContext ctx, string? tag = null) => ScriptImpulses.Hears(ctx, tag);
}
