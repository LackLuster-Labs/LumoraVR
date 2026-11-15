// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Impulses/Send Impulse", Capability.Events, Description = "Runs every On Impulse with this tag under target, now, before next, on this machine. heard is how many ran. Exclude Disabled skips switched-off slots and nodes. With Wait on, next waits for their Delays and awaits too.",
    Keywords = "dynamic impulse, broadcast, trigger by tag, call receivers, message, signal, event bus, wait for receivers")]
[WaitsFor("wait")]
public sealed class SendImpulse : ActionNode
{
    [return: Port("heard")]
    public static int Run(ScriptContext ctx, Slot? target, string? tag, bool excludeDisabled = false, [Setting] bool wait = false)
        => ScriptImpulses.Send(ctx, target, tag, excludeDisabled, nameof(OnImpulse), null, static (sent, by) => new ImpulseReceived(sent, by), wait);
}
