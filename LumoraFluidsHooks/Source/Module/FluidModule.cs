// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Lumora.Core;
using Lumora.Core.Localization;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Fluids.Hooks;

// runs inside godot's .NET entry point before its function pointers are set, so a godot call here is an access
// violation on every bloody launch
// data folder isnt pinned yet so no logging. loads both module assemblies before the protocol schema hash is first
// computed
// a failure must not stop the launch, logged at first locale change -xlinka
public static class FluidModule
{
    private static int _booted;
    private static Exception? _bootError;
    private static bool _reported;

    public static bool Booted => Volatile.Read(ref _booted) != 0 && _bootError == null;

    public static int HookCount { get; private set; }

    public static void Boot()
    {
        if (Interlocked.Exchange(ref _booted, 1) != 0)
            return;
        try
        {
            LocaleManager.Changed += ReportOnce;
            // fluid hooks draw, a server keeps the components and the data only and notes the hooks as left out -
            // xlinka
            HookCount = Lumora.Core.Engine.IsDedicatedServer
                ? World.HookTypes.RegisterFromAssembly(typeof(FluidModule).Assembly, _ => false)
                : World.HookTypes.RegisterFromAssembly(typeof(FluidModule).Assembly);
            FluidModuleData.Register();
            FluidGpu.Current = FluidGpuDevice.Instance;
        }
        catch (Exception ex)
        {
            _bootError = ex;
        }
    }

    private static void ReportOnce()
    {
        if (_reported)
            return;
        _reported = true;
        LocaleManager.Changed -= ReportOnce;
        if (_bootError != null)
            LumoraLogger.Error($"Fluids: module boot failed: {_bootError}");
        foreach (var problem in FluidModuleData.Problems)
            LumoraLogger.Warn($"Fluids: {problem}");
    }
}
