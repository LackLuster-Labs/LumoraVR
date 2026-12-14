// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

// the simple world page's ways in, all on the shared join path the big Worlds screen presses too
internal static class QuickWorldJoin
{
    // null = on its way (or waiting for a place), else the plain reason it can't go
    public static string? Join(LiveSession session)
    {
        var block = WorldDirectory.CanJoin(session);
        if (block == JoinBlock.AlreadyHere)
            return Focus(session.SessionId) ? null : QuickWorldWords.Block(block);
        if (block == JoinBlock.Full)
            return JoinFlow.WaitForSpace(session.Entry) ? null : QuickWorldWords.Block(block);
        if (block != JoinBlock.None)
            return QuickWorldWords.Block(block);
        if (JoinFlow.Stage == JoinStage.Joining)
            return QuickWorldLocale.Busy(JoinFlow.WorldName).Resolve();
        return JoinFlow.Join(session.Entry) ? null : QuickWorldWords.Block(JoinBlock.NoAddress);
    }

    private static bool Focus(string sessionId)
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null)
            return false;
        foreach (var world in manager.Worlds)
        {
            if (world != null && !world.IsDestroyed && string.Equals(world.SessionID.Value, sessionId, StringComparison.Ordinal))
            {
                manager.FocusWorld(world);
                return true;
            }
        }
        return false;
    }

    public static Task<PublishedWorlds.Opened> StartPrivate(string worldId)
        => PublishedWorlds.OpenAsync(worldId, World.WorldAccessLevel.Private);
}
