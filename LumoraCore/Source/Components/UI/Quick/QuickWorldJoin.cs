// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Templates;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

internal static class QuickWorldJoin
{
    private const int MostPeople = 16;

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

    private static World? Find(string sessionId)
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null)
            return null;
        foreach (var world in manager.Worlds)
        {
            if (world != null && !world.IsDestroyed && !world.IsUserspace
                && (string.Equals(world.SessionID.Value, sessionId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(world.Session?.Metadata?.SessionId, sessionId, StringComparison.OrdinalIgnoreCase)))
                return world;
        }
        return null;
    }

    private static bool Focus(string sessionId)
    {
        if (Find(sessionId) is not { } world)
            return false;
        Engine.Current!.WorldManager.FocusWorld(world);
        return true;
    }

    public static bool InFront(LiveSession session)
        => Find(session.SessionId) is { } world && ReferenceEquals(world, Engine.Current?.WorldManager?.FocusedWorld);

    // null = on its way, else the reason it failed
    public static async Task<string?> Open(QuickWorldEntry entry, World.WorldAccessLevel access)
    {
        if (entry.Template is { } template)
        {
            var manager = Engine.Current?.WorldManager;
            var world = manager?.HostNewWorld(template, entry.Name, access, MostPeople, WorldTemplates.DefaultMode(template));
            return world != null ? null : PublishedWorldWords.Failed.Resolve();
        }
        if (entry.IsSave)
        {
            var saved = await SavedWorldLink.OpenWorldAsync(entry.ItemId!, InventorySync.Account ?? string.Empty, entry.ItemFolder ?? Inventory.Root,
                entry.Name, new WorldHostChoices(null, access, null, null)).ConfigureAwait(false);
            return saved.World != null ? null : saved.Refusal ?? PublishedWorldWords.Failed.Resolve();
        }
        if (!entry.Published)
            return PublishedWorldWords.NotFound.Resolve();
        var opened = await PublishedWorlds.OpenAsync(entry.WorldId!, access).ConfigureAwait(false);
        return opened.World != null ? null : PublishedWorldWords.Problem(opened.Code, opened.Message);
    }
}
