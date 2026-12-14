// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Management;
using Lumora.Core.Security.Integrity;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static class PublishedWorldDoor
{
    public enum Way { Focused, JoinedFriend, Joined, Hosted, Refused }

    public sealed record Outcome(Way Way, string? Code = null, string? Message = null, World? World = null,
        WorldLoadingOperation? Joining = null);

    private static readonly TimeSpan BrowserWait = TimeSpan.FromSeconds(4);

    // a session the owner opened from the save isnt one, it can hold anything and lists as the save
    public static World? OpenHere(string worldId)
    {
        var worlds = Engine.Current?.WorldManager?.Worlds;
        if (worlds == null)
            return null;
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = worlds[i];
            if (world == null || world.IsDestroyed)
                continue;
            if (string.Equals(world.PublishedWorldId, worldId, StringComparison.Ordinal)
                || (!world.IsAuthority && string.Equals(world.RootSlot?.GetComponent<WorldSettings>()?.PublishedFrom.Value, worldId, StringComparison.Ordinal)))
                return world;
        }
        return null;
    }

    public static async Task<Outcome> GoAsync(string worldId, bool focus = true)
    {
        var engine = Engine.Current;
        var client = engine?.CDNClient;
        var manager = engine?.WorldManager;
        var userspace = manager?.UserspaceWorld;
        if (client == null || manager == null || userspace == null)
            return new Outcome(Way.Refused, "not-ready");

        var read = await client.GetPublishedWorld(worldId).ConfigureAwait(false);
        if (read.Failed || read.Data == null)
        {
            if (read.Status is System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.NotFound)
                PublishedWorldLookup.RememberGone(worldId, read.Error);
            return new Outcome(Way.Refused, read.Error ?? "unreachable", read.Message);
        }
        var world = read.Data;
        PublishedWorldLookup.Remember(world);

        var open = OpenHere(worldId);
        if (open != null)
        {
            if (focus)
                await OnWorld(userspace, () => manager.FocusWorld(open)).ConfigureAwait(false);
            return new Outcome(Way.Focused, World: open);
        }

        var browser = await BrowserAsync(userspace).ConfigureAwait(false);
        var (session, friend) = browser == null ? (null, false) : await PickAsync(browser, worldId).ConfigureAwait(false);
        if (session != null)
        {
            var loader = engine!.WorldLoadingService;
            if (loader != null && loader.IsLoading)
                return new Outcome(Way.Refused, "already-joining");
            WorldLoadingOperation? joining = null;
            World? joined = null;
            await OnWorld(userspace, () =>
            {
                string name = string.IsNullOrEmpty(session.Name) ? world.Name : session.Name;
                if (loader != null)
                    joining = loader.JoinSessionAsync(name, session.AllJoinUrls, focusWhenReady: focus, listedWorldId: session.ListedWorldId);
                else
                {
                    joined = manager.JoinSession(name, session.JoinUrl.Host, session.JoinUrl.Port > 0 ? (ushort)session.JoinUrl.Port : (ushort)0);
                    if (focus)
                        manager.SwitchToWorld(joined);
                }
            }).ConfigureAwait(false);
            return new Outcome(friend ? Way.JoinedFriend : Way.Joined, World: joined, Joining: joining);
        }

        var opened = await PublishedWorlds.OpenAsync(worldId, focus: focus).ConfigureAwait(false);
        return opened.World != null
            ? new Outcome(Way.Hosted, World: opened.World)
            : new Outcome(Way.Refused, opened.Code ?? "open-failed", opened.Message);
    }

    public static async Task<(SessionListEntry? Session, bool WithFriend)> PickAsync(SessionBrowser browser, string worldId)
    {
        var social = Engine.Current?.Social;
        if (social != null)
        {
            foreach (var friend in social.Friends)
            {
                var presence = friend.Presence;
                if (presence == null || !presence.Joinable || string.IsNullOrEmpty(presence.SessionId)
                    || !string.Equals(presence.WorldId, worldId, StringComparison.Ordinal))
                    continue;
                var found = await browser.FindSessionAsync(presence.SessionId!).ConfigureAwait(false);
                if (Joinable(found))
                    return (found, true);
            }
        }

        SessionListEntry? best = null;
        foreach (var entry in browser.GetSessions())
        {
            if (!string.Equals(entry.WorldId, worldId, StringComparison.Ordinal) || !Joinable(entry))
                continue;
            if (best == null || entry.ActiveUsers > best.ActiveUsers)
                best = entry;
        }
        return (best, false);
    }

    // true when a press would join instead of host, from PickAsync's two sources without waiting on either
    public static bool WouldJoin(string worldId)
    {
        var social = Engine.Current?.Social;
        if (social != null)
        {
            foreach (var friend in social.Friends)
            {
                var presence = friend.Presence;
                if (presence is { Joinable: true } && !string.IsNullOrEmpty(presence.SessionId)
                    && string.Equals(presence.WorldId, worldId, StringComparison.Ordinal))
                    return true;
            }
        }
        var browser = Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot?.GetComponent<SessionBrowser>();
        if (browser == null)
            return false;
        foreach (var entry in browser.GetSessions())
        {
            if (string.Equals(entry.WorldId, worldId, StringComparison.Ordinal) && Joinable(entry))
                return true;
        }
        return false;
    }

    // starts the session list on its own world, safe from another world's thread
    public static void WakeBrowser()
    {
        var userspace = Engine.Current?.WorldManager?.UserspaceWorld;
        userspace?.RunSynchronously(() =>
        {
            var root = userspace.RootSlot;
            if (root == null)
                return;
            (root.GetComponent<SessionBrowser>() ?? root.AttachComponent<SessionBrowser>()).StartScanning();
        });
    }

    internal static bool Joinable(SessionListEntry? entry)
        => entry != null && entry.JoinUrl != null && entry.HasSpace && BuildIdentity.Matches(entry.VersionHash);

    internal static async Task<SessionBrowser?> BrowserAsync(World userspace)
    {
        SessionBrowser? browser = null;
        await OnWorld(userspace, () =>
        {
            var root = userspace.RootSlot;
            if (root == null)
                return;
            browser = root.GetComponent<SessionBrowser>() ?? root.AttachComponent<SessionBrowser>();
            browser.StartScanning();
        }).ConfigureAwait(false);
        if (browser == null)
            return null;
        var until = DateTime.UtcNow + BrowserWait;
        while (!browser.DirectoryAnswered && DateTime.UtcNow < until)
            await Task.Delay(100).ConfigureAwait(false);
        return browser;
    }

    private static Task OnWorld(World world, Action act)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.RunSynchronously(() =>
        {
            try
            {
                act();
                done.TrySetResult();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }
}
