// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// an on lapses by itself so a graph that stops or forgets the off doesnt leave dots up for ever
[Node("World/Chat/Set Chat Typing", Capability.UsersAffect, Description = "Shows or hides the local user's typing dots. They go after 10 s without another call, or once a line sends. Only from their avatar, their items or nodes they made.",
    Keywords = "chat, typing, typing dots, typing indicator, writing")]
public sealed class SetChatTyping : ActionNode
{
    public static void Run(ScriptContext ctx, bool typing = true)
    {
        if (ScriptChat.AsPerson(ctx) is { } chat)
            chat.HoldTyping(typing);
    }
}
