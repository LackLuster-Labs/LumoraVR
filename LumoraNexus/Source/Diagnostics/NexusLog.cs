// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Diagnostics;

public enum NexusLogLevel
{
    Log,
    Warn,
    Error,
    Debug
}

public static class NexusLog
{
    // set at startup before any transport starts. null goes back to the console sink, never drops lines
    public static Action<NexusLogLevel, string> Sink
    {
        get => _sink;
        set => _sink = value ?? WriteConsole;
    }

    private static Action<NexusLogLevel, string> _sink = WriteConsole;

    public static bool EnableDebug { get; set; }

    public static void Log(string message) => _sink(NexusLogLevel.Log, message);

    public static void Warn(string message) => _sink(NexusLogLevel.Warn, message);

    public static void Error(string message) => _sink(NexusLogLevel.Error, message);

    public static void Debug(string message)
    {
        if (EnableDebug)
            _sink(NexusLogLevel.Debug, message);
    }

    private static void WriteConsole(NexusLogLevel level, string message)
    {
        // a sink must never throw into the transport thread that logged the line
        try
        {
            if (level == NexusLogLevel.Error)
                Console.Error.WriteLine($"[Nexus/{level}] {message}");
            else
                Console.WriteLine($"[Nexus/{level}] {message}");
        }
        catch (Exception)
        {
        }
    }
}
