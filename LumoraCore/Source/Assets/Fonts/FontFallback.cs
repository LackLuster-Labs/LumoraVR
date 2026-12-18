// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Core.Assets;

// fallback fonts are local and never synchronized - xlinka
public interface IFontFallbackSource
{
    // null when no font on this machine has it or the one that does is still loading, see Pending
    FontAsset? FontFor(int codepoint);
    FontAsset? CachedFontFor(int codepoint);
    bool SupportsFile(string path);

    bool Pending(int codepoint);

    // bumps when a font that was loading becomes drawable
    int Generation { get; }

    // font families on this machine, with cjk only the ones that draw Chinese, Japanese or Korean. empty where the
    // system cant list them - xlinka
    IReadOnlyList<string> InstalledFamilies(bool cjk) => Array.Empty<string>();

    // the file a listed family loads from, null when there isnt one of its own - xlinka
    string? FileOf(string family) => null;
}

public static class FontFallback
{
    public static IFontFallbackSource? Source { get; set; }

    // Absolute paths belong to this device. Keep them out of account sync and settings exports.
    private const string GeneralKey = "Device.FontFallback";
    private const string CjkKey = "Device.FontFallback.Cjk";
    public sealed record Selection(string General, string Cjk, int Revision);
    private static volatile Selection _selection = new("", "", 0);
    public static Selection Selected => _selection;

    internal static void LoadPreferences()
    {
        string general = Settings.ReadValue(GeneralKey, "");
        string cjk = Settings.ReadValue(CjkKey, "");
        if (!IsFontPath(general)) general = "";
        if (!IsFontPath(cjk)) cjk = "";
        var old = _selection;
        if (general != old.General || cjk != old.Cjk)
            _selection = new Selection(general, cjk, old.Revision + 1);
    }

    // same choices under a new revision, so every text drawn from a fallback reshapes
    public static void Reselect()
    {
        var old = _selection;
        _selection = old with { Revision = old.Revision + 1 };
    }

    private static bool IsFontPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal))
            return false;
        return Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc";
    }

    internal static bool TrySetPath(bool cjk, string value)
    {
        string path = value.Trim().Trim('"');
        if (path.Length != 0)
        {
            if (!IsFontPath(path) || !File.Exists(path) || Source?.SupportsFile(path) != true)
                return false;
            path = Path.GetFullPath(path);
        }
        Settings.WriteValue(cjk ? CjkKey : GeneralKey, path);
        LoadPreferences();
        return true;
    }

    // drawn as nothing and taking no room, so joiners variation selectors bidi controls and soft hyphen
    public static bool IsInvisible(int codepoint) => codepoint switch
    {
        0x00AD or 0x034F or 0x061C or 0x180E or 0xFEFF => true,
        >= 0x200B and <= 0x200F => true,
        >= 0x202A and <= 0x202E => true,
        >= 0x2060 and <= 0x206F => true,
        >= 0xFE00 and <= 0xFE0F => true,
        >= 0xE0000 and <= 0xE0FFF => true,
        _ => false,
    };
}
