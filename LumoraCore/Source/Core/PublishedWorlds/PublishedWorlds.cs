// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Management;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static class PublishedWorlds
{
    public sealed record Opened(World? World, string? Code, string? Message);

    private static LumoraClient? Client => Engine.Current?.CDNClient;

    public static List<string> TagsOf(World world)
        => WorldTags.Clean(world?.RootSlot?.GetComponent<WorldSettings>()?.Tags);

    // publishes with the source world's tags unless the draft sets its own
    public static Task<ApiResponse<PublishedWorldInfo>> PublishSaveAsync(World? world, string itemId, PublishedWorldDraft? draft = null)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return Task.FromResult(ApiResponse<PublishedWorldInfo>.Fail(System.Net.HttpStatusCode.Unauthorized, "Not signed in"));
        var body = (draft ?? new PublishedWorldDraft()) with { ItemId = itemId };
        if (body.Tags == null && world != null)
            body = body with { Tags = TagsOf(world) };
        return client.PublishWorld(body);
    }

    // hosts a new session, account default join level unless access is given
    public static async Task<Opened> OpenAsync(string worldId, World.WorldAccessLevel? access = null, WorldHostChoices? choices = null,
        bool focus = true)
    {
        var client = Client;
        var manager = Engine.Current?.WorldManager;
        if (client == null || manager == null || !client.IsAuthenticated)
            return new Opened(null, "not-signed-in", Localization.LocaleText.Keyed("Worlds.Published.SignInToOpen", "Sign in to open a world.").Resolve());

        var hosting = await client.GetPublishedWorldHostTicket(worldId).ConfigureAwait(false);
        var info = hosting.Data?.World;
        if (hosting.Failed || info?.Version == null)
            return new Opened(null, hosting.Error, hosting.Message);

        var entry = new InventoryEntry(info.Id, info.Name, InventoryEntryKind.World, info.UpdatedAt, info.Version.TotalBytes, 0,
            info.Version.Mode ?? string.Empty, info.Version.FileHash, info.ThumbnailHash, Inventory.Root, null);
        var (path, problem) = await Inventory.FetchToCacheAsync(entry).ConfigureAwait(false);
        if (path == null)
            return new Opened(null, "fetch-failed", problem);

        // WorldManager treats a world with the home name as this machine's home and writes it over the home file
        string ownName = Management.WorldManager.IsLocalHomeName(info.Name) ? "Published world" : info.Name;
        string worldName = choices?.SessionName ?? ownName;
        var opened = new TaskCompletionSource<Opened>(TaskCreationOptions.RunContinuationsAsynchronously);
        var userspace = manager.UserspaceWorld;
        if (userspace == null)
            return new Opened(null, "open-failed", null);
        userspace.RunSynchronously(() =>
        {
            var world = manager.OpenSavedWorld(path, worldName, fromCloudRecord: true, access: choices?.Access ?? access, loaded: w =>
            {
                choices?.Apply(w, ownName);
                Settle(w, info);
            }, focus: focus, fixedPort: choices?.Port, mature: info.Mature || choices?.Mature == true);
            world?.SetPublishedWorld(info.Id, hosting.Data!.Ticket, info.Mature);
            opened.TrySetResult(new Opened(world, world == null ? "open-failed" : null, null));
        });
        return await opened.Task.ConfigureAwait(false);
    }

    private static void Settle(World world, PublishedWorldInfo info)
    {
        var settings = world.Configuration;
        if (settings == null)
            return;
        using (world.EnterConfigEdit())
        {
            settings.Tags.Clear();
            foreach (var tag in WorldTags.Clean(info.Tags))
                settings.Tags.Add(tag);
            if (Enum.TryParse<WorldMode>(info.ModeLock, ignoreCase: true, out var mode))
                settings.Mode.Value = mode;
            settings.PublishedFrom.Value = info.Id;
            // so guests see 18+ on the session switch without looking up the published record
            if (info.Mature)
                settings.Mature.Value = true;
        }
    }

    // a session opened from a published save shows that world so guests get its copy rule
    // it still lists as the save, its content may have moved on from the published version
    public static async void FollowSave(World world, string itemId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated || string.IsNullOrEmpty(itemId))
            return;
        try
        {
            var found = await client.GetPublishedWorldsFromItem(itemId).ConfigureAwait(false);
            if (found.Data?.Items is { Count: > 0 } items)
                Follow(world, items[0]);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Couldn't ask which world a save stands behind: {ex.Message}");
        }
    }

    // the owner deleted the published world from this session's page
    public static void Unfollow(World? world)
    {
        if (world == null)
            return;
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed || !world.IsAuthority || world.Configuration is not { } settings)
                return;
            using (world.EnterConfigEdit())
                settings.PublishedFrom.Value = string.Empty;
        });
    }

    // same, for a world published from the running session
    public static void Follow(World? world, PublishedWorldInfo info)
    {
        PublishedWorldLookup.Remember(info);
        if (world == null)
            return;
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed || !world.IsAuthority || world.Configuration is not { } settings)
                return;
            using (world.EnterConfigEdit())
                settings.PublishedFrom.Value = info.Id;
        });
    }
}
