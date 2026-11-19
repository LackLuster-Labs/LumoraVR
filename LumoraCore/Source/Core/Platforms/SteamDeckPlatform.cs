// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Core;

public static class SteamDeckPlatform
{
    private const string SimulateFlag = "--simulate-steam-deck";

    public static bool IsSimulated { get; }

    // env and board checks, read once
    public static bool DetectedLocally { get; }

    // inside gamescope, one fullscreen window, nothing else to click, no title bar to drag
    public static bool IsGamescope { get; }

    private static bool _steamSaysDeck;
    private static bool _bigPicture;
    private static bool _standaloneHeadset;

    // Steam reports Deck on a Frame too, cheers Steam. a headset the platform layer recognised is never a Deck -xlinka
    public static bool IsSteamDeck => !_standaloneHeadset && (IsSimulated || DetectedLocally || _steamSaysDeck);

    public static void ReportStandaloneHeadset() => _standaloneHeadset = true;

    // big picture mode, on a Deck or a TV. steam's on-screen keyboard is there in both
    public static bool InBigPicture => _bigPicture || IsSteamDeck;

    public static bool SteamAnswered { get; private set; }

    static SteamDeckPlatform()
    {
        foreach (var arg in Environment.GetCommandLineArgs())
        {
            if (string.Equals(arg?.Trim(), SimulateFlag, StringComparison.OrdinalIgnoreCase))
                IsSimulated = true;
        }

        try
        {
            DetectedLocally = Environment.GetEnvironmentVariable("SteamDeck") == "1" || BoardIsDeck();
            IsGamescope = IsSimulated
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GAMESCOPE_WAYLAND_DISPLAY"))
                || string.Equals(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"), "gamescope", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
        }
    }

    private static bool BoardIsDeck()
    {
        if (!OperatingSystem.IsLinux())
            return false;
        const string product = "/sys/devices/virtual/dmi/id/product_name";
        const string vendor = "/sys/devices/virtual/dmi/id/board_vendor";
        if (!File.Exists(product))
            return false;
        string name = File.ReadAllText(product).Trim();
        string maker = File.Exists(vendor) ? File.ReadAllText(vendor).Trim() : string.Empty;
        return (name == "Jupiter" || name == "Galileo") && (maker.Length == 0 || maker.StartsWith("Valve", StringComparison.OrdinalIgnoreCase));
    }

    // called by the platform layer once steam is up, and again whenever big picture may have changed
    public static void ReportSteam(bool steamDeck, bool bigPicture)
    {
        _steamSaysDeck = steamDeck;
        _bigPicture = bigPicture;
        SteamAnswered = true;
    }

    public static string Describe()
    {
        if (_standaloneHeadset)
            return $"standalone headset, not a Steam Deck{(_steamSaysDeck ? " (Steam says Deck)" : string.Empty)}";
        if (!IsSteamDeck && !IsGamescope)
            return "not a Steam Deck";
        string what = IsSteamDeck ? "Steam Deck" : "gamescope session";
        string how = IsSimulated ? "SIMULATED" : _steamSaysDeck ? "Steam says so" : DetectedLocally ? "environment/board" : "gamescope";
        return $"{what} ({how}{(IsGamescope ? ", gamescope" : string.Empty)}{(_bigPicture ? ", big picture" : string.Empty)})";
    }
}
