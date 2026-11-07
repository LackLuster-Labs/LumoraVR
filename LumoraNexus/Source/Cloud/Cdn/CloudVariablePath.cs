// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Nexus.Cloud.Cdn;

// the accounts service's path rules, checked here so a bad path never costs a call
// definition owner id, a dot, the subpath, split at the first dot. ASCII letters, digits, '.', '-' and '_' only
// owner is an account (U-) or a group (G-), at most 64 chars. subpath 1 to 256
public static class CloudVariablePath
{
    public const int OwnerMax = 64;
    public const int SubpathMax = 256;

    public static bool IsAccount(string? id) => id != null && id.StartsWith("U-", System.StringComparison.Ordinal);

    public static bool IsGroup(string? id) => id != null && id.StartsWith("G-", System.StringComparison.Ordinal);

    public static bool IsOwner(string? id)
    {
        if (id == null || id.Length < 3 || id.Length > OwnerMax || !(IsAccount(id) || IsGroup(id)))
            return false;
        foreach (char c in id)
        {
            if (!IsOwnerChar(c))
                return false;
        }
        return true;
    }

    public static bool TrySplit(string? path, out string owner, out string subpath)
    {
        owner = string.Empty;
        subpath = string.Empty;
        if (string.IsNullOrEmpty(path))
            return false;
        int dot = path.IndexOf('.');
        if (dot <= 0 || dot == path.Length - 1)
            return false;
        foreach (char c in path)
        {
            if (!IsOwnerChar(c) && c != '.')
                return false;
        }
        string head = path[..dot];
        string tail = path[(dot + 1)..];
        if (!IsOwner(head) || tail.Length > SubpathMax)
            return false;
        owner = head;
        subpath = tail;
        return true;
    }

    public static bool IsSubpath(string? subpath)
    {
        if (string.IsNullOrEmpty(subpath) || subpath.Length > SubpathMax)
            return false;
        foreach (char c in subpath)
        {
            if (!IsOwnerChar(c) && c != '.')
                return false;
        }
        return true;
    }

    public static string Join(string owner, string subpath) => owner + "." + subpath;

    private static bool IsOwnerChar(char c)
        => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_';
}
