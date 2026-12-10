// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

// where a published world runs, set by its creator. a badge only, never a reason to hide it -xlinka
public static class WorldPlatforms
{
    public const string TagPrefix = "platform:";

    // not said
    public const string Unknown = "";

    // works on standalone headsets and phones as well as PC
    public const string Standalone = "standalone";

    public const string PcOnly = "pc";

    public static string Normalize(string? raw)
    {
        var id = raw?.Trim().ToLowerInvariant();
        return id is Standalone or PcOnly ? id : Unknown;
    }

    public static string Tag(string platform) => TagPrefix + platform;
}
