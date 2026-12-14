// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Chat/Send Chat Message", Capability.UsersAffect, Description = "Says a line in world chat as the local user, as if they typed it. Only from nodes wholly theirs: their avatar, their items or nodes they made. Anywhere else it fails.",
    Keywords = "chat, say, talk, speak, message, text chat, mute, text to speech")]
public sealed class SendChatMessage : ActionNode
{
    public static void Run(ScriptContext ctx, string? text)
    {
        if (ScriptChat.AsPerson(ctx) is { } chat)
            ScriptChat.Queued(ctx, chat.TrySend(text), text);
    }
}
