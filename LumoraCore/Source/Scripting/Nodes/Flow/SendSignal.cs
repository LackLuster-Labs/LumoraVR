// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Signals/Send Signal", Capability.Events, Description = "Runs every On Signal with this tag under target, now, before next, on this machine. heard is how many ran. Active Only skips switched-off slots and nodes. With Wait on, next waits for their Delays and awaits too.",
    Keywords = "broadcast, trigger by tag, call receivers, message, event bus, wait for receivers")]
[WaitsFor("wait")]
[FormerName("SendImpulse", Ports = "excludeDisabled=activeOnly")]
public sealed class SendSignal : ActionNode
{
    [return: Port("heard")]
    public static int Run(ScriptContext ctx, Slot? target, string? tag, bool activeOnly = false, [Setting] bool wait = false)
        => ScriptSignals.Send(ctx, target, tag, activeOnly, nameof(OnSignal), null, static (sent, by) => new SignalReceived(sent, by), wait);
}
