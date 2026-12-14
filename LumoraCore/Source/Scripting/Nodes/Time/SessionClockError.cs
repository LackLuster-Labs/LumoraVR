// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// seconds, half the quickest probe round trip plus remaining catch-up. 0 on host, -1 before the first reply
[Node("Time/Session Clock Error", Description = "Estimates how far this machine's session clock may differ from the host's, in seconds.",
    Keywords = "latency, clock offset, ping, sync error, drift")]
public sealed class SessionClockError : ReadNode
{
    [return: Port("seconds")]
    public static double Run(ScriptContext ctx) => ctx.World.SessionClock.EstimatedError;
}
