// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Server.Config;

// preset:Grid, published:<world id>, item:<owner>/<folder>/<item>, the game's inventory share link
// lumora-inventory:<owner>/item/<item>, file:<path>. an item's owner is an account or a group, a group's world comes
// out of the group's inventory. a share link names no folder, the server reads the item to find it - xlinka
public sealed record WorldSource(WorldSourceKind Kind, string Value)
{
    public string ItemOwner { get; init; } = string.Empty;
    public string ItemFolder { get; init; } = string.Empty;

    public bool IsGroupItem => Kind == WorldSourceKind.Item && IsGroupId(ItemOwner);

    public static bool IsGroupId(string? id) => id != null && id.StartsWith("G-", StringComparison.Ordinal) && IsPlainId(id);

    public static bool IsAccountId(string? id) => id != null && id.StartsWith("U-", StringComparison.Ordinal) && IsPlainId(id);

    public static readonly IReadOnlyList<string> Presets = new[] { "Grid", "Scratch", "Shaders" };

    public override string ToString() => Kind switch
    {
        WorldSourceKind.Preset => "preset:" + Value,
        WorldSourceKind.Published => "published:" + Value,
        WorldSourceKind.Item => ItemFolder.Length == 0 ? $"{Lumora.Core.Inventory.LinkPrefix}{ItemOwner}/item/{Value}"
            : $"item:{ItemOwner}/{ItemFolder}/{Value}",
        _ => "file:" + Value,
    };

    // null with the reason in problem when the text isn't a world - xlinka
    public static WorldSource? Parse(string? text, string baseFolder, out string? problem)
    {
        problem = null;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            problem = "needs a world, like \"preset:Grid\", \"published:<world id>\", \"item:<owner>/<folder>/<item>\", a lumora-inventory: share link or \"file:<path>\"";
            return null;
        }
        // a share link pasted after item: by habit reads the same as the link alone - xlinka
        if (text.StartsWith("item:", StringComparison.OrdinalIgnoreCase)
            && text.Substring(5).TrimStart().StartsWith(Lumora.Core.Inventory.LinkPrefix, StringComparison.OrdinalIgnoreCase))
            text = text.Substring(5).TrimStart();
        if (text.StartsWith(Lumora.Core.Inventory.LinkPrefix, StringComparison.OrdinalIgnoreCase))
            return ParseLink(text, out problem);
        int colon = text.IndexOf(':');
        string kind = colon > 0 ? text.Substring(0, colon).Trim().ToLowerInvariant() : string.Empty;
        string rest = colon > 0 ? text.Substring(colon + 1).Trim() : string.Empty;
        switch (kind)
        {
            case "preset":
                foreach (var name in Presets)
                {
                    if (string.Equals(name, rest, StringComparison.OrdinalIgnoreCase))
                        return new WorldSource(WorldSourceKind.Preset, name);
                }
                problem = string.Equals(rest, "LocalHome", StringComparison.OrdinalIgnoreCase)
                    ? "the local home isn't something a server hosts"
                    : $"'{rest}' is not a preset, use one of {string.Join(", ", Presets)}";
                return null;
            case "published":
                if (!IsPlainId(rest))
                {
                    problem = "a published world id is letters, digits, '-' and '_' only";
                    return null;
                }
                return new WorldSource(WorldSourceKind.Published, rest);
            case "item":
                var parts = rest.Split('/');
                if (parts.Length != 3 || !IsPlainId(parts[0]) || !IsPlainId(parts[1]) || !IsPlainId(parts[2]))
                {
                    problem = "an inventory world is item:<owner id>/<folder id>/<item id>";
                    return null;
                }
                if (!IsAccountId(parts[0]) && !IsGroupId(parts[0]))
                {
                    problem = $"'{parts[0]}' owns no inventory, the owner is an account (U-...) or a group (G-...)";
                    return null;
                }
                return new WorldSource(WorldSourceKind.Item, parts[2]) { ItemOwner = parts[0], ItemFolder = parts[1] };
            case "file":
                if (rest.Length == 0)
                {
                    problem = "file: needs a path to a saved world";
                    return null;
                }
                string full;
                try
                {
                    full = Path.GetFullPath(Path.IsPathRooted(rest) ? rest : Path.Combine(baseFolder, rest));
                }
                catch (Exception ex)
                {
                    problem = $"'{rest}' is not a usable path ({ex.Message})";
                    return null;
                }
                return new WorldSource(WorldSourceKind.File, full);
            default:
                problem = $"'{text}' doesn't say what kind of world it is, start it with preset:, published:, item:, lumora-inventory: or file:";
                return null;
        }
    }

    private static WorldSource? ParseLink(string text, out string? problem)
    {
        problem = null;
        string link = Lumora.Core.Inventory.LinkPrefix + text.Substring(Lumora.Core.Inventory.LinkPrefix.Length);
        if (!Lumora.Core.Inventory.TryReadLink(link, out var owner, out var kind, out var id))
        {
            problem = $"'{text}' isn't an inventory share link, those read {Lumora.Core.Inventory.LinkPrefix}<owner>/item/<item id>";
            return null;
        }
        if (kind != "item")
        {
            problem = "that share link is a folder and a folder isn't a world, share the world item itself (its link ends in /item/<id>)";
            return null;
        }
        if (!IsAccountId(owner) && !IsGroupId(owner))
        {
            problem = $"'{owner}' owns no inventory, the owner is an account (U-...) or a group (G-...)";
            return null;
        }
        return new WorldSource(WorldSourceKind.Item, id) { ItemOwner = owner };
    }

    // same rule the account service uses for ids that go into api paths - xlinka
    public static bool IsPlainId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 128)
            return false;
        foreach (char c in id)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'))
                return false;
        }
        return true;
    }
}
