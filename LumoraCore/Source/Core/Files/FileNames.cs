// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lumora.Core.Files;

// a synced file name is whatever a modified peer wrote so every display and every disk write goes through here
public static class FileNames
{
    private const int MaxLength = 180;
    private const string Fallback = "file";
    private const string UnsafeSuffix = ".unsafe";

    private static readonly HashSet<string> ReservedStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // the shell reads these once a folder shows them, an icon path on a share leaks the viewers credentials, ffs
    private static readonly HashSet<string> ActsInFolderExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".scf", ".pif", ".website", ".desktop", ".library-ms", ".searchconnector-ms",
        ".appref-ms", ".settingcontent-ms", ".glk", ".inetloc", ".webloc",
    };

    private static readonly HashSet<string> ActsInFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "autorun.inf", "thumbs.db", "folder.htt", ".directory",
    };

    private static readonly HashSet<string> RunsExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".msi", ".msp", ".scr", ".cpl", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".hta", ".jar", ".reg", ".dll", ".sys", ".ocx", ".sh", ".bash", ".run", ".appimage", ".apk",
        ".app", ".command", ".py", ".pyw", ".deb", ".rpm", ".gadget", ".application",
    };

    public static string Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Fallback;

        int cut = name.LastIndexOfAny(new[] { '/', '\\' });
        var last = cut >= 0 ? name.Substring(cut + 1) : name;

        var kept = new StringBuilder(last.Length);
        foreach (char c in last)
        {
            if (char.IsControl(c) || IsBidiOrInvisible(c))
                continue;
            if (c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
            {
                kept.Append('_');
                continue;
            }
            kept.Append(c);
        }

        var clean = kept.ToString().Trim('.', ' ', '\t');
        if (clean.Length == 0)
            return Fallback;

        var stem = clean;
        int dot = clean.IndexOf('.');
        if (dot > 0)
            stem = clean.Substring(0, dot);
        if (ReservedStems.Contains(stem.TrimEnd()))
            clean = "_" + clean;

        if (clean.Length > MaxLength)
        {
            var extension = Path.GetExtension(clean);
            if (extension.Length >= MaxLength)
                extension = string.Empty;
            clean = clean.Substring(0, MaxLength - extension.Length).TrimEnd(' ', '.') + extension;
        }
        return clean;
    }

    // name a copy lands under. shortcut-like files get a suffix so the shell ignores them until renamed
    public static string ForDisk(string? name)
    {
        var clean = Clean(name);
        return ActsInFolder(clean) ? clean + UnsafeSuffix : clean;
    }

    public static bool ActsInFolder(string? name)
    {
        var clean = Clean(name);
        return ActsInFolderNames.Contains(clean) || ActsInFolderExtensions.Contains(Path.GetExtension(clean));
    }

    public static bool RunsPrograms(string? name) => RunsExtensions.Contains(Path.GetExtension(Clean(name)));

    public static string Extension(string? name) => Path.GetExtension(Clean(name)).ToLowerInvariant();

    // extension in caps, FILE when there is none
    public static string Badge(string? name)
    {
        var ext = Path.GetExtension(Clean(name));
        if (string.IsNullOrEmpty(ext) || ext.Length < 2)
            return "FILE";
        ext = ext.Substring(1).ToUpperInvariant();
        return ext.Length > 5 ? ext.Substring(0, 5) : ext;
    }

    public static string FormatBytes(long bytes)
    {
        const long KB = 1024;
        const long MB = KB * 1024;
        const long GB = MB * 1024;
        if (bytes >= GB) return $"{bytes / (double)GB:0.0} GB";
        if (bytes >= MB) return $"{bytes / (double)MB:0.0} MB";
        if (bytes >= KB) return $"{bytes / (double)KB:0.0} KB";
        return $"{bytes} B";
    }

    private static bool IsBidiOrInvisible(char c)
        => c is '؜' or '​' or '‌' or '‍' or '‎' or '‏' or '﻿'
           || (c >= '‪' && c <= '‮')
           || (c >= '⁦' && c <= '⁩');
}
