// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// compile out on mobile: no Steamworks on Android, a type merely mentioning a Steamworks type can't load
// init fails with 'Could not load type of field SteamNetworkManager:_listenerMap' before any runtime check -xlinka
#if GODOT_PC

using System;
using Steamworks;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

public static class SteamManager
{
    private const uint AppId = 4237370;

    public static bool Initialized { get; private set; }

    public static bool Initialize()
    {
        try
        {
            if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("SteamAppId")))
            {
                global::Godot.OS.SetEnvironment("SteamAppId", AppId.ToString());
                global::Godot.OS.SetEnvironment("SteamGameId", AppId.ToString());
            }

            SteamNative.Initialize();
            Initialized = SteamAPI.Init();

            if (!Initialized)
                LumoraLogger.Warn("SteamManager: SteamAPI.Init() failed - Steam may not be running");
            else
            {
                LumoraLogger.Log($"SteamManager: Initialized (AppId={AppId}, User={SteamFriends.GetPersonaName()})");
                SteamPhotoLibrary.Initialize();
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SteamManager: Init exception: {ex.Message}");
        }

        return true;
    }

    public static void RunCallbacks()
    {
        if (Initialized) SteamAPI.RunCallbacks();
    }

    public static void Shutdown()
    {
        if (!Initialized) return;
        SteamPhotoLibrary.Shutdown();
        SteamAPI.Shutdown();
        Initialized = false;
        LumoraLogger.Log("SteamManager: Shutdown");
    }
}
#endif
