// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Nexus.Cloud;

namespace Lumora.Core;

// a running session moving onto a group or off one. the door reads the id and the level, the lists read the group
// tags and the roster follows the id, so all of it has to move in one go or the door checks one group while the
// lists show another. host only, on the world's own update -xlinka
public static class GroupHostingSwitch
{
    // null = nobody's, the session goes back to the ordinary level given. the Session tab gives Private
    public static bool Apply(World world, GroupHosting? group, World.WorldAccessLevel fallback)
    {
        if (world == null || world.IsDestroyed || !world.IsAuthority || Management.WorldManager.IsLocalHome(world))
            return false;
        var config = world.Configuration;
        if (config == null)
            return false;

        string id = group?.GroupId?.Trim() ?? string.Empty;
        string was = config.HostGroupId.Value ?? string.Empty;
        using (world.EnterConfigEdit())
        {
            // id first, the level's change handler reads it to pick what the lists get told
            config.HostGroupId.Value = id;
            config.AccessLevel.Value = id.Length > 0
                ? group!.MembersOnly ? World.WorldAccessLevel.GroupMembers : World.WorldAccessLevel.GroupPublic
                : SettingsCatalog.DefaultJoinLevel.Clamp(fallback);
        }
        var level = config.AccessLevel.Value;
        // the level's change handler only fires on a change, a saved group world reopened on its own group and tier
        // would sit Private and never list, so the visibility follows the level here every time
        var visibility = WorldSettings.ToVisibility(level, id.Length > 0);
        using (world.EnterConfigEdit())
            config.IsPublic.Value = visibility == SessionVisibility.Public;
        var session = world.Session;
        session?.UpdateMetadata(metadata =>
        {
            GroupSessionTags.Stamp(metadata.Tags, id, group?.GroupTag ?? string.Empty);
            GroupSessionTags.StampAccess(metadata.Tags, id, level);
        });
        // a visibility change pushes or registers the listing itself, tags in
        bool moved = session?.Metadata is { } listed && listed.Visibility != visibility;
        session?.SetVisibility(visibility);
        if (!moved)
            session?.RefreshListing();

        var root = world.RootSlot;
        var roster = root?.GetComponent<Components.GroupHostRoster>();
        if (roster == null && id.Length > 0)
            root?.AttachComponent<Components.GroupHostRoster>();
        else if (roster != null && !string.Equals(was, id, System.StringComparison.Ordinal))
            roster.GroupChanged();
        return true;
    }
}
