// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// goes out from whichever machine runs it, so behind an event that fires on one or every machine posts its own copy
[Node("World/Chat/Send Chat As World", Capability.WorldWrite, Description = "Posts a line in world chat from the world itself, shown apart from people. Only the world's own nodes can. Each machine that runs it posts once, so put it behind an event that fires on one.",
    Keywords = "chat, announce, announcement, broadcast, npc, world message, system message")]
public sealed class SendChatAsWorld : ActionNode
{
    public static void Run(ScriptContext ctx, string? text)
    {
        if (ScriptChat.AsWorld(ctx) is { } chat)
            ScriptChat.Queued(ctx, chat.TryPostAsWorld(text), text);
    }
}
