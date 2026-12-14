// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Signals/On Signal With Value", Description = "Runs when a Send Signal With Value of this type and tag is sent to a slot this node stands under, inside that sender's flow, with its value.",
    Keywords = "receive value, listen for tag, on message")]
[WaitedOn]
[FormerName("OnImpulseWithValue")]
public sealed class OnSignalWithValue<T> : EventNode<SignalValue<T>>
{
    public static bool Fires(ScriptContext ctx, string? tag = null) => ScriptSignals.Hears(ctx, tag);
}
