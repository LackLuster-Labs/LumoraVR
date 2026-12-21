// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Godot;
using Lumora.Server;
using Lumora.Server.Config;

namespace Lumora.Source.Godot.Bootstrap;

// the only place the game reaches the server code. only the server build gets past Active, so the game never loads
// the server assembly at all - xlinka
public static class ServerBoot
{
    public const int ConfigFailed = 2;
    // a project run from the editor can try server mode with this, an exported game never reads it - xlinka
    public const string DevFlag = "--dev-server";

    // the server is its own export, the dedicated_server feature is what makes it one - xlinka
    public static bool Active => _active ??= OS.HasFeature("dedicated_server") || (OS.HasFeature("editor") && LaunchArgs.HasFlag(DevFlag));

    private static bool? _active;

    // the game is never run without a window, only the server build is - xlinka
    public static bool WindowlessGame => !Active && !OS.HasFeature("editor") && DisplayName() == "headless";

    public const int WindowlessExit = 1;

    public const string WindowlessLine = "Lumora: this is the game and it needs a window. To host without one, run the Lumora server build.";

    private static string DisplayName()
    {
        try
        {
            return DisplayServer.GetName();
        }
        catch (Exception)
        {
            return "headless";
        }
    }

    // object on purpose, a field typed from the server assembly could make the runtime fetch it with this class -
    // xlinka
    private static object? _load;
    private static object? _runtime;

    private static ServerRuntime? Runtime => _runtime as ServerRuntime;

    // read once, the data folder needs it before the runner exists. errors go to stderr, there is no console yet -
    // xlinka
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string? DataFolder()
    {
        var load = Load();
        return load.Config?.Server.DataFolder;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool ConfigOk() => Load().Ok;

    private static string? _console;

    // first thing on Windows, before anything prints, see WindowsConsole - xlinka
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void UseConsole() => _console = Lumora.Server.Terminal.WindowsConsole.Use();

    // before the first line reaches the log file, so a server that keeps no files never makes one - xlinka
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void EarlySettings()
    {
        var config = Load().Config;
        if (config == null)
            return;
        Lumora.Core.Logging.Logger.WriteFile = config.Server.WriteLogFiles;
        Lumora.Core.Logging.Logger.LogFolder = config.Server.LogFolder;
        Lumora.Core.Engine.CacheFolder = config.Server.CacheFolder;
    }

    private static ConfigLoad Load()
    {
        if (_load is ConfigLoad known)
            return known;
        string path = ServerRuntime.ConfigPath(LaunchArgs.ReadValue(ServerRuntime.ConfigFlag));
        var load = ServerConfig.Load(path);
        _load = load;
        foreach (var problem in load.Problems)
            Console.Error.WriteLine($"{(problem.Warning ? "config warning" : "config error")}: {problem}");
        if (!load.Ok)
            Console.Error.WriteLine($"Lumora server not started, fix {path} and try again");
        return load;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Prepare(Action<int> quit)
    {
        var config = Load().Config;
        if (config == null)
            return;
        var runtime = new ServerRuntime();
        _runtime = runtime;
        runtime.Prepare(config, quit);
        if (_console != null)
            Lumora.Core.Logging.Logger.Log($"Console: {_console}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int TickRate() => Runtime?.TickRate ?? 60;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool WantsSteam() => Runtime?.WantsSteam ?? false;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Begin(Lumora.Core.Engine engine) => Runtime?.Begin(engine);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Frame(double workMs) => Runtime?.Frame(workMs);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Shutdown()
    {
        Runtime?.Shutdown();
        _runtime = null;
    }
}
