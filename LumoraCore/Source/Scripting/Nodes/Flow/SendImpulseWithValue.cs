// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Impulses/Send Impulse With Value", Capability.Events, Description = "Runs every On Impulse With Value of this type and tag under target, now, before next, on this machine, handing it value. heard is how many ran. With Wait on, next waits for their Delays and awaits too.",
    Keywords = "dynamic impulse with value, broadcast value, trigger by tag, send value, message, signal, wait for receivers")]
[WaitsFor("wait")]
public sealed class SendImpulseWithValue<T> : ActionNode
{
    [return: Port("heard")]
    public static int Run(ScriptContext ctx, Slot? target, string? tag, T value, bool excludeDisabled = false, [Setting] bool wait = false)
        => ScriptImpulses.Send(ctx, target, tag, excludeDisabled, nameof(OnImpulseWithValue<T>), ScriptTypes.Get(typeof(T)).Name,
            (sent, by) => new ImpulseValue<T>(sent, value, by), wait);
}
