// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Host;

// what a supervisor reads when the process ends - xlinka
public static class ExitCodes
{
    public const int Clean = 0;
    public const int Failure = 1;
    public const int Config = 2;
    public const int Key = 3;
    public const int WorldCrashed = 4;
    public const int NoWorlds = 5;

    public static string Describe(int code) => code switch
    {
        Clean => "clean stop",
        Config => "config error",
        Key => "host key missing or refused",
        WorldCrashed => "a world crashed and its policy is exit",
        NoWorlds => "no world is running and none will restart",
        _ => "unexpected failure",
    };
}
