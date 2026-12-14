// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Media;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Play To End", Capability.WorldWrite, Description = "Starts playback from the beginning and reports when it reaches the end or stops early. Retired: Play, then Wait For Stop.",
    Hidden = true)]
[Answers("ended", "stopped")]
public sealed class PlayToEnd : AwaitNode<MediaStopped>
{
    public static void Start(ScriptContext ctx, AwaitTicket<MediaStopped> ticket, Slot? slot)
    {
        IPlayable? started = null;
        try
        {
            ScriptMedia.Control(ctx, slot, playable =>
            {
                playable.Play();
                started = playable;
            });
        }
        catch
        {
            ticket.Abandon();
            throw;
        }
        ScriptMediaWaits.UntilStopped(ctx, ticket, started);
    }
}
