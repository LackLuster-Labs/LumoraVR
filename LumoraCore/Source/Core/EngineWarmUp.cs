// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Lumora.Core.Components.Audio;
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
            Physics.ShapeBuildQueue.Prestart();
            if (RuntimeFeature.IsDynamicCodeCompiled)
                PrepareOneShot();
            // last, so nothing in it can stop the collider workers or the one-shot sounds. a standalone or a phone has no
            // ahead-of-time code to start from and what it costs there is unmeasured, so those stay as they were -xlinka
            int members = Engine.UseConstrainedResources ? 0 : WorkerInitializer.PrepareSyncMembers();
            LumoraLogger.Log($"Warm-up: node registries, {types} worker types and {members} sync member methods ready in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
        }
        catch (Exception ex)
        {
            var cause = ex;
            while (cause is System.Reflection.TargetInvocationException or TypeInitializationException && cause.InnerException != null)
                cause = cause.InnerException;
            LumoraLogger.Warn($"Warm-up stopped early: {cause.GetType().Name}: {cause.Message}\n{cause.StackTrace}");
        }
    }

    private static void PrepareOneShot()
    {
        const BindingFlags methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in new[] { typeof(PlayOneShot), typeof(ScriptSounds) })
        {
            foreach (var method in type.GetMethods(methods))
                if (!method.ContainsGenericParameters)
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }
        foreach (var type in new[] { typeof(AudioClipPlayer), typeof(AudioOutput), typeof(OneShotSound) })
        {
            if (type.GetConstructor(Type.EmptyTypes) is { } constructor)
                RuntimeHelpers.PrepareMethod(constructor.MethodHandle);
        }
    }
}
