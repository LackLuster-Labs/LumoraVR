// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Signals/Send Signal With Value", Capability.Events, Description = "Runs every On Signal With Value of this type and tag under target, now, before next, on this machine, handing it value. heard is how many ran. With Wait on, next waits for their Delays and awaits too.",
    Keywords = "broadcast value, trigger by tag, send value, message, wait for receivers")]
[WaitsFor("wait")]
[FormerName("SendImpulseWithValue", Ports = "excludeDisabled=activeOnly")]
public sealed class SendSignalWithValue<T> : ActionNode
{
    [return: Port("heard")]
    public static int Run(ScriptContext ctx, Slot? target, string? tag, T value, bool activeOnly = false, [Setting] bool wait = false)
        => ScriptSignals.Send(ctx, target, tag, activeOnly, nameof(OnSignalWithValue<T>), ScriptTypes.Get(typeof(T)).Name,
            (sent, by) => new SignalValue<T>(sent, value, by), wait);
}
