// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using DiscordRPC;
using Lumora.Core.Localization;

namespace Lumora.Source.Godot.Bootstrap;

// Closed = Private world, a Discord invite names a Discord user so theres nothing to put on the hosts invite book
// no join secret so Discord offers neither
public sealed record DiscordPresenceState(string SessionId, string Name, string Mode, int Users, int MaxUsers,
    bool Public, bool AllowJoin, bool Networked, IReadOnlyList<Uri> Addresses, bool Closed = false);

public static class DiscordPresence
{
    public static readonly LocaleText InviteName = "Discord.Invite.Name".AsLocale("Discord invite");
    private static readonly LocaleText Unnamed = "Discord.Presence.Unnamed".AsLocale("Unnamed world");
    private static readonly LocaleText InUserspace = "Discord.Presence.InUserspace".AsLocale("In Userspace");
    private static readonly LocaleText PublicWorld = "Discord.Presence.Public".AsLocale("Public world");
    private static readonly LocaleText PrivateWorld = "People.Where.Private".AsLocale("In a private world");
    private static readonly LocaleText Userspace = "Discord.Presence.Userspace".AsLocale("Userspace");

    private static LocaleText WorldKind(bool isPublic, string mode) => isPublic
        ? "Discord.Presence.PublicMode".AsLocale("Public world · {0, select, Social {Social} Event {Event} other {Builder}}", mode)
        : "Discord.Presence.PrivateMode".AsLocale("Private world · {0, select, Social {Social} Event {Event} other {Builder}}", mode);

    public static RichPresence Build(DiscordPresenceState? world, DateTime started, string version)
    {
        bool isPublic = world is { Public: true, Networked: true };
        int users = Math.Max(1, world?.Users ?? 1);
        int capacity = world?.Networked == true ? Math.Max(users, world.MaxUsers) : users;
        string identity = world?.SessionId ?? "userspace";
        if (string.IsNullOrWhiteSpace(identity)) identity = "local";
        if (Encoding.UTF8.GetByteCount(identity) > 128)
            identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var presence = new RichPresence
        {
            Details = isPublic ? Text(string.IsNullOrWhiteSpace(world!.Name) ? Unnamed.Resolve() : world.Name) : null,
            State = (world == null ? InUserspace : isPublic ? PublicWorld : PrivateWorld).Resolve(),
            Timestamps = new Timestamps(started),
            Assets = new Assets
            {
                LargeImageKey = "lumoravr",
                LargeImageText = Text("LumoraVR " + version),
                SmallImageKey = isPublic ? "status_public" : "status_private",
                SmallImageText = world == null ? Userspace.Resolve() : Text(WorldKind(isPublic, world.Mode).Resolve()),
            },
            Party = new Party
            {
                ID = identity,
                Size = users,
                Max = capacity,
                Privacy = isPublic ? Party.PrivacySetting.Public : Party.PrivacySetting.Private,
            },
        };
        if (world is { Networked: true, AllowJoin: true, Closed: false } && users < capacity
            && DiscordJoinLink.BestAddress(world.Addresses) is { } address)
            presence.Secrets = new Secrets { JoinSecret = address.AbsoluteUri };
        return presence;
    }

    // discord limits these fields in UTF-8 bytes, not UTF-16 chars
    private static string Text(string value)
    {
        var result = new StringBuilder();
        int bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 128) break;
            result.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        return result.ToString();
    }
}
