// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Threading.Tasks;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;

namespace Lumora.Core;

// a world saved while hosted for a group goes back on that group only for someone who may still host for it, Builder
// and up like the Host for picker, anyone else gets it at the join level they open any world with. till the service
// answers it sits Private behind the members door so nothing lists it early -xlinka
internal static class SavedGroupHosting
{
    public static readonly LocaleText OffTitle = "Worlds.SavedGroup.Off.Title".AsLocale("Not hosted for its group");
    public static readonly LocaleText OffText =
        "Worlds.SavedGroup.Off.Text".AsLocale("You can't host for the group this world was saved for, so it opens as an ordinary session.");

    private readonly record struct Answer(bool Known, bool May, bool Member, string Tag);

    // from the load, world thread. a server puts its config's access on instead
    public static void Resume(World world, World.WorldAccessLevel fallback)
    {
        var settings = world.Configuration;
        string groupId = settings?.HostGroupId.Value ?? string.Empty;
        if (groupId.Length == 0 || Engine.IsDedicatedServer || Management.WorldManager.IsLocalHome(world))
            return;
        bool membersOnly = settings!.AccessLevel.Value != World.WorldAccessLevel.GroupPublic;
        _ = Task.Run(async () =>
        {
            var answer = await Ask(groupId).ConfigureAwait(false);
            world.RunSynchronously(() => Settle(world, groupId, membersOnly, fallback, answer));
        });
    }

    private static async Task<Answer> Ask(string groupId)
    {
        var client = Engine.Current?.CDNClient;
        if (client == null || !client.IsAuthenticated)
            return new Answer(true, false, false, string.Empty);
        try
        {
            var info = await client.GetGroup(groupId).ConfigureAwait(false);
            if (info.Success && info.Data is { } group)
                return new Answer(true, HostForGroups.CanHost(group.MyRole), !string.IsNullOrEmpty(group.MyRole), group.Tag ?? string.Empty);
            // gone, hidden from this account or never joined, all of it means not theirs to host for
            if (info.Status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                return new Answer(true, false, false, string.Empty);
        }
        catch (Exception)
        {
        }
        return new Answer(false, false, false, string.Empty);
    }

    // world thread. a big load can still be building when the answer lands, so it waits for the world to run
    private static void Settle(World world, string groupId, bool membersOnly, World.WorldAccessLevel fallback, Answer answer)
    {
        if (world.IsDestroyed || world.IsDisposed || world.State == World.WorldState.Failed)
            return;
        if (world.State != World.WorldState.Running || world.IsSessionStartPending)
        {
            world.RunInUpdates(1, () => Settle(world, groupId, membersOnly, fallback, answer));
            return;
        }
        // moved on or off a group from the Session tab in the meantime, that pick stands
        if (!string.Equals(world.Configuration?.HostGroupId.Value, groupId, StringComparison.Ordinal))
            return;
        if (!answer.Known)
        {
            Logging.Logger.Warn($"SavedGroupHosting: no answer about group {groupId}, '{world.WorldName.Value}' stays unlisted behind its members door");
            return;
        }
        if (answer.May)
        {
            GroupHostingSwitch.Apply(world, new GroupHosting(groupId, answer.Tag, membersOnly), fallback);
            return;
        }
        GroupHostingSwitch.Apply(world, null, fallback);
        // a member below Builder expected the group's world, anyone else just opened a world
        if (answer.Member)
            ToolNotice.Say(world, OffTitle.Resolve(), OffText.Resolve());
    }
}
