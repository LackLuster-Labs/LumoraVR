// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading;
using Lumora.Core.Scripting;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public static class EngineWarmUp
{
    private static int _started;

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        var thread = new Thread(Run)
        {
            Name = "Lumora warm-up",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
        };
        thread.Start();
    }

    private static void Run()
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            _ = ScriptEnvironment.Registry;
            _ = ShaderGraphLanguage.Instance.Registry;
            int types = WorkerInitializer.WarmUp(typeof(Worker).Assembly);
            LumoraLogger.Log($"Warm-up: node registries and {types} worker types ready in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
        }
        catch (Exception ex)
        {
            var cause = ex;
            while (cause is System.Reflection.TargetInvocationException or TypeInitializationException && cause.InnerException != null)
                cause = cause.InnerException;
            LumoraLogger.Warn($"Warm-up stopped early: {cause.GetType().Name}: {cause.Message}\n{cause.StackTrace}");
        }
    }
}
