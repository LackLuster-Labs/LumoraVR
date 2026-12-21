// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;

namespace Lumora.Server.Host;

// what the inventory's refusal means for a server, one plain line each. null = nothing it said about the item, try
// again later - xlinka
public static class ItemWords
{
    public const string NoOpenRight = "no-open-right";
    public const string HostToken = "host-token";
    public const string NoSaveRight = "no-save-right";

    public static bool IsGroup(string owner) => owner.StartsWith("G-", System.StringComparison.Ordinal);

    public static string? Open(HttpStatusCode status, string? error, string owner, string item) => status switch
    {
        HttpStatusCode.Forbidden when error == NoOpenRight => Locked(owner, item),
        HttpStatusCode.Forbidden when error == HostToken && IsGroup(owner) =>
            $"group {owner} won't hand item {item} to the server: it isn't a world, or the key's owner isn't in the group",
        HttpStatusCode.Forbidden when IsGroup(owner) => $"group {owner} refused world {item} to the key's owner",
        HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized =>
            $"item {item} isn't the key owner's to host, or it is gone: a server hosts worlds from its owner's own inventory or from a group they may host for",
        HttpStatusCode.NotFound => IsGroup(owner)
            ? $"group {owner} has no world {item}, check the item in its inventory"
            : $"there is no item {item} in {owner}'s inventory any more, it may have been deleted",
        _ => null,
    };

    public static string Locked(string owner, string item)
        => $"group {owner} keeps world {item} shut for the key owner's role, the group's open rule has to let them open it";

    public static string NotAWorld(string item, string kind)
    {
        string what = kind.Trim().ToLowerInvariant();
        string article = what.Length > 0 && "aeiou".Contains(what[0]) ? "an" : "a";
        return $"item {item} is {(what.Length == 0 ? "not a world" : $"{article} {what}, not a world")}, a server hosts saved worlds only";
    }

    public static string Save(string group)
        => $"group {group} doesn't let the key's owner save worlds there (no SaveItems right), nothing was saved over it";
}
