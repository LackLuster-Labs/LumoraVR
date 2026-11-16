// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

// await nodes watch, polled once per update on the world thread from the update after start till a result
// a stopped script cancels the watch with no result, a throwing poll ends it the same way -xlinka
internal static class ScriptWaits
{
    public static void Watch<T>(ScriptContext ctx, AwaitTicket<T> ticket, Func<(string Exit, T Payload)?> look) where T : struct
        => ctx.World.StartCoroutine(Watching(ticket, look));

    private static IEnumerator Watching<T>(AwaitTicket<T> ticket, Func<(string Exit, T Payload)?> look) where T : struct
    {
        while (true)
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                yield break;
            }
            (string Exit, T Payload)? answer;
            try
            {
                answer = look();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Loom: a wait on {ticket.NodeId} stopped: {ex.Message}");
                ticket.Abandon();
                yield break;
            }
            if (answer is { } done)
            {
                ticket.Answer(done.Exit, done.Payload);
                yield break;
            }
            yield return null;
        }
    }
}
