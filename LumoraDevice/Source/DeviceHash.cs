// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Lumora.Device;

// the salt is fixed per kind so the same machine hashes the same for everyone, the server peppers it again before
// storing. changing the prefix or the normalising orphans every device ban on record, so dont - xlinka
public static class DeviceHash
{
    public const string Prefix = "lumora-device/1";
    public const int Length = 43;

    public static string Of(string kind, string normalised)
    {
        var bytes = Encoding.UTF8.GetBytes(Prefix + "\n" + kind + "\n" + normalised);
        return Base64Url(SHA256.HashData(bytes));
    }

    // serials and ids: no whitespace, upper case. the profile keeps single spaces between words
    public static string Normalise(string kind, string raw)
    {
        var text = raw.Trim().TrimEnd('\0', '.').Trim();
        var builder = new StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || c == '\0')
            {
                space = true;
                continue;
            }
            if (space && kind == DeviceKinds.HardwareProfile && builder.Length > 0)
                builder.Append(' ');
            space = false;
            builder.Append(char.ToUpperInvariant(c));
        }
        return builder.ToString();
    }

    public static bool LooksLikeHash(string? value)
    {
        if (value == null || value.Length != Length)
            return false;
        foreach (char c in value)
        {
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))
                return false;
        }
        return true;
    }

    public static string Base64Url(ReadOnlySpan<byte> bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
