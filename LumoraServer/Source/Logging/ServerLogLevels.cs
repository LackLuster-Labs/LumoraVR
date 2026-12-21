// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Logging;

public static class ServerLogLevels
{
    public static bool TryParse(string? text, out ServerLogLevel level)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "debug": level = ServerLogLevel.Debug; return true;
            case "info": case "log": level = ServerLogLevel.Info; return true;
            case "warn": case "warning": level = ServerLogLevel.Warn; return true;
            case "error": level = ServerLogLevel.Error; return true;
            default: level = ServerLogLevel.Info; return false;
        }
    }

    public static string Word(ServerLogLevel level) => level switch
    {
        ServerLogLevel.Debug => "DEBUG",
        ServerLogLevel.Warn => "WARN",
        ServerLogLevel.Error => "ERROR",
        _ => "INFO",
    };

    public static readonly string[] Names = { "debug", "info", "warn", "error" };

    public static ServerLogLevel Max(ServerLogLevel a, ServerLogLevel b) => (int)a >= (int)b ? a : b;
}
