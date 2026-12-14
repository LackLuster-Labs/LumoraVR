// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;

namespace Lumora.Core.Components.Chat;

// how far the local user has read each worlds chat, the session tab and the open chat box both count as reading
// only lines from other people count as unread, own lines and world posts never do, userspace thread - xlinka
public static class ChatSeen
{
    private sealed class Mark
    {
        public WorldChatLine? Line;
        public int Version = -1;
        public int Unread;
    }

    private static readonly ConditionalWeakTable<WorldChat, Mark> Marks = new();

    public static void Read(WorldChat? chat)
    {
        if (chat == null || chat.IsDestroyed)
            return;
        var mark = Marks.GetOrCreateValue(chat);
        var history = chat.History;
        int count = history.Count;
        mark.Line = count > 0 ? history[count - 1] : mark.Line;
        mark.Unread = 0;
        mark.Version = chat.Version;
    }

    public static int Unread(WorldChat? chat)
    {
        if (chat == null || chat.IsDestroyed)
            return 0;
        var mark = Marks.GetOrCreateValue(chat);
        if (mark.Version == chat.Version)
            return mark.Unread;
        var history = chat.History;
        int count = history.Count;
        int start = 0;
        if (mark.Line != null)
        {
            // gone off the front of the history means every line left came after it
            for (int i = count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(history[i], mark.Line))
                {
                    start = i + 1;
                    break;
                }
            }
        }
        int unread = 0;
        for (int i = start; i < count && i < history.Count; i++)
        {
            var line = history[i];
            if (!line.Own && !line.FromWorld && !line.IsBlocked)
                unread++;
        }
        mark.Unread = unread;
        mark.Version = chat.Version;
        return unread;
    }
}
