// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Wait For Stop", Capability.WorldRead, Description = "Waits for playback to finish or stop, with separate flow outputs for each outcome.",
    Keywords = "wait, await, finished, ended, on end, done, until stopped")]
[Answers("ended", "stopped")]
public sealed class AwaitMediaStop : AwaitNode<MediaStopped>
{
    public static void Start(ScriptContext ctx, AwaitTicket<MediaStopped> ticket, Slot? slot)
        => ScriptMediaWaits.UntilStopped(ctx, ticket, ScriptMedia.Find(ctx, slot));
}
