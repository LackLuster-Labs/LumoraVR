// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Chat;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// world chat only, with no history replay. Friend messages stay in the social service.
// filter blocked senders before raising events so graphs cannot redisplay hidden messages - xlinka
[Node("World/Chat/On Chat Message", Description = "A line arrived in this world's chat, from a person or the world. Fires on the updating user's machine, the host's with nobody set. Never sees private messages or people you blocked.",
    Keywords = "chat, message, said, text chat, chat command, npc, listen")]
public sealed class OnChatMessage : EventNode<ChatMessageHeard>
{
    public static bool Fires(ScriptContext ctx, User? updatingUser = null, bool skipIfNull = false)
        => ScriptEventRules.Updates(ctx, updatingUser, skipIfNull);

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
