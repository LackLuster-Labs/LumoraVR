// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Text;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Files;

// parse shortcuts as text without shell resolution and accept HTTP(S) only - xlinka
public static class LinkShortcut
{
    public const int MaxBytes = 64 * 1024;

    public static Uri? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            return null;
        string text = Decode(bytes);
        return text.Contains("<plist", StringComparison.OrdinalIgnoreCase) ? FromPlist(text) : FromIni(text);
    }

    // a .url keeps it under [InternetShortcut], a .desktop under [Desktop Entry] when its Type is Link
    private static Uri? FromIni(string text)
    {
        string section = string.Empty;
        bool desktopLink = false;
        Uri? shortcut = null;
        Uri? desktop = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
                continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line.Substring(1, line.Length - 2).Trim();
                continue;
            }
            int equals = line.IndexOf('=');
            if (equals <= 0)
                continue;
            var key = line.Substring(0, equals).Trim();
            var value = line.Substring(equals + 1).Trim();
            if (section.Equals("InternetShortcut", StringComparison.OrdinalIgnoreCase) && key.Equals("URL", StringComparison.OrdinalIgnoreCase))
                shortcut ??= Web(value);
            else if (section.Equals("Desktop Entry", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("Type", StringComparison.OrdinalIgnoreCase))
                    desktopLink = value.Equals("Link", StringComparison.OrdinalIgnoreCase);
                else if (key.Equals("URL", StringComparison.OrdinalIgnoreCase) || key.Equals("URL[$e]", StringComparison.OrdinalIgnoreCase))
                    desktop ??= Web(value);
            }
        }
        return shortcut ?? (desktopLink ? desktop : null);
    }

    private static Uri? FromPlist(string text)
    {
        int key = text.IndexOf("<key>URL</key>", StringComparison.OrdinalIgnoreCase);
        if (key < 0)
            return null;
        int open = text.IndexOf("<string>", key, StringComparison.OrdinalIgnoreCase);
        if (open < 0)
            return null;
        open += "<string>".Length;
        int close = text.IndexOf("</string>", open, StringComparison.OrdinalIgnoreCase);
        return close < 0 ? null : Web(WebUtility.HtmlDecode(text.Substring(open, close - open)).Trim());
    }

    private static Uri? Web(string value)
        => Uri.TryCreate(value.Trim('"'), UriKind.Absolute, out var url) && LinkFetcher.IsWebAddress(url) ? url : null;

    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes.Slice(2));
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes.Slice(2));
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            bytes = bytes.Slice(3);
        // a .url is written in the system codepage, an address in one is ascii either way
        return Encoding.UTF8.GetString(bytes).Replace("\r", string.Empty);
    }
}
