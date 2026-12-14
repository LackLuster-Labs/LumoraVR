// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Signals/On Signal", Description = "Runs when a Send Signal with this tag is sent to a slot this node stands under, inside that sender's flow, on its machine. user is the person behind the sending flow.",
    Keywords = "receive, listen for tag, on message, event bus")]
[WaitedOn]
[FormerName("OnImpulse")]
public sealed class OnSignal : EventNode<SignalReceived>
{
    public static bool Fires(ScriptContext ctx, string? tag = null) => ScriptSignals.Hears(ctx, tag);
}
