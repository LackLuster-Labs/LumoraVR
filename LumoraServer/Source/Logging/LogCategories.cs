// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Server.Logging;

// game lines carry no category, so the name in front of the first colon picks one. anything unknown is "game" - xlinka
public static class LogCategories
{
    public const string Server = "server";
    public const string World = "world";
    public const string Net = "net";
    public const string Save = "save";
    public const string Key = "key";
    public const string Command = "cmd";
    public const string Assets = "assets";
    public const string Script = "script";
    public const string Engine = "engine";
    public const string Game = "game";

    public static readonly IReadOnlyList<string> All = new[] { Server, World, Net, Save, Key, Command, Assets, Script, Engine, Game };

    private static readonly (string Prefix, string Category)[] Prefixes =
    {
        ("[lnl]", Net), ("[lnt]", Net), ("[lnq]", Net), ("BackendSessionDirectoryClient", Net), ("Session", Net), ("LNL", Net),
        ("NetworkNode", Net), ("Relay", Net), ("PortMap", Net), ("LANAnnouncer", Net), ("LANDiscovery", Net), ("Transport", Net),
        ("WorldManager", World), ("World", World), ("Moderation", World), ("UserSpawnPoint", World), ("Missing-root", World),
        ("Userspace", World), ("WorldLoadingService", World), ("PublishedWorlds", World), ("Permissions", World),
        ("Inventory", Save), ("InventorySync", Save), ("WorldStorage", Save), ("CloudAssetPacker", Save),
        ("Asset", Assets), ("Texture", Assets), ("Mesh", Assets), ("PixelBuffers", Assets), ("ContentCache", Assets),
        ("AssetFetcher", Assets), ("Shader", Assets), ("Material", Assets), ("Video", Assets), ("Audio", Assets), ("Import", Assets),
        ("Script", Script), ("Loom", Script), ("Graph", Script),
        ("Engine", Engine), ("LumoraEngineRunner", Engine), ("Settings", Engine), ("MemoryWatch", Engine), ("GcWatch", Engine),
        ("Thread pool", Engine), ("Data folder", Engine), ("Runtime", Engine), ("Build", Engine), ("Hook", Engine),
    };

    public static bool IsKnown(string? name)
    {
        foreach (var category in All)
        {
            if (string.Equals(category, name?.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string Canonical(string name)
    {
        foreach (var category in All)
        {
            if (string.Equals(category, name.Trim(), StringComparison.OrdinalIgnoreCase))
                return category;
        }
        return Game;
    }

    public static string Of(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return Game;
        var span = text.AsSpan().TrimStart();
        foreach (var (prefix, category) in Prefixes)
        {
            if (span.StartsWith(prefix, StringComparison.Ordinal))
                return category;
        }
        return Game;
    }
}
