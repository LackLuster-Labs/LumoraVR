// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Chat;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// world chat only, no history replay, friend messages stay in the social service
// blocked senders get filtered before the event fires so a graph cant redisplay a hidden message - xlinka
[Node("World/Chat/On Chat Line", Description = "A line arrived in this world's chat, from a person or the world. Fires on the runner's machine, the host's with nobody set. Never sees private messages or people you blocked.",
    Keywords = "chat, message, said, text chat, chat command, npc, listen")]
[FormerName("OnChatMessage", Ports = "updatingUser=runner,skipIfNull=needsRunner")]
public sealed class OnChatLine : EventNode<ChatMessageHeard>
{
    public static bool Fires(ScriptContext ctx, User? runner = null, bool needsRunner = false)
        => ScriptEventRules.Updates(ctx, runner, needsRunner);

    public static void Listen(EventHearing<ChatMessageHeard> hearing)
    {
        if (WorldChat.For((hearing.Home ?? hearing.Slot)?.World) is not { } chat)
            return;
        Action<WorldChatLine> heard = line =>
        {
            if (!line.IsBlocked)
                hearing.Raise(new ChatMessageHeard(line.User, line.Text, line.Sent, line.Own, line.FromWorld));
        };
        chat.LineAdded += heard;
        hearing.Until(() => chat.LineAdded -= heard);
    }
}
