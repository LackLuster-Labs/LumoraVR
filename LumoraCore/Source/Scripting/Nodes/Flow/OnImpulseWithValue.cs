// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Impulses/On Impulse With Value", Description = "Runs when a Send Impulse With Value of this type and tag is sent to a slot this node stands under, inside that sender's flow, with its value.",
    Keywords = "dynamic impulse receiver with value, receive value, listen for tag, on signal, on message")]
[WaitedOn]
public sealed class OnImpulseWithValue<T> : EventNode<ImpulseValue<T>>
{
    public static bool Fires(ScriptContext ctx, string? tag = null) => ScriptImpulses.Hears(ctx, tag);
}
