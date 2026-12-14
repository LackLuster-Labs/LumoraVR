// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// ExecutionContext carries the task world and lifetime owner across awaits - xlinka
internal sealed class WorldTaskScope
{
    public readonly World World;
    public readonly IWorldElement? Owner;

    public WorldTaskScope(World world, IWorldElement? owner)
    {
        World = world;
        Owner = owner;
    }

    // dead when its world or its starting worker is gone. null owner = world-scoped, lives until the world goes
    public bool IsAlive
    {
        get
        {
            if (World == null || World.IsDisposed || World.IsDestroyed)
                return false;
            if (Owner == null)
                return true;
            return !Owner.IsDestroyed
                && Owner.World != null
                && Owner is not Worker { IsRemoved: true };
        }
    }

    public string Describe()
        => Owner != null ? $"{Owner.GetType().Name} in '{World?.Name}'" : $"world '{World?.Name}'";
}

// no SynchronizationContext on purpose, plain await resumes anywhere, only ToWorld returns to the world thread
// implicit marshalling can deadlock a library await against the update loop -xlinka
public static class WorldContext
{
    private static readonly AsyncLocal<WorldTaskScope?> _scope = new AsyncLocal<WorldTaskScope?>();

    private static readonly Action<Action> _runContinuation = continuation =>
    {
        // an exception escaping on a pool thread kills the process, this is the last frame we own before the runtimes
        try { continuation(); }
        catch (Exception ex) { LumoraLogger.Error($"World task continuation failed: {ex}"); }
    };

    private static readonly Action<Task, object?> _reportFailure = (task, state) =>
    {
        var error = task.Exception;
        if (error == null)
            return;
        LumoraLogger.Error($"World task failed ({(state as WorldTaskScope)?.Describe()}): {error.GetBaseException()}");
    };

    internal static WorldTaskScope? Scope => _scope.Value;

    public static World? CurrentWorld => _scope.Value?.World;

    public static IWorldElement? CurrentOwner => _scope.Value?.Owner;

    public static bool IsOwnerAlive => _scope.Value?.IsAlive ?? false;

    // inline when the caller is already on the world thread
    public static ToWorldAwaitable ToWorld() => new ToWorldAwaitable(_scope.Value);

    // inline when the caller is already off the world thread
    public static ToBackgroundAwaitable ToBackground() => new ToBackgroundAwaitable(_scope.Value);

    // next update, never the current one
    public static NextUpdateAwaitable NextUpdate() => new NextUpdateAwaitable(_scope.Value);

    // only legal inside an async method, the builder rewinds the execution context around the sync prologue
    // from an ordinary method the scope leaks into the caller. call once, up front
    public static void Enter(World world, IWorldElement? owner = null)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        _scope.Value = new WorldTaskScope(world, owner);
    }

    internal static void Start(World? world, IWorldElement? owner, Func<Task>? body)
    {
        if (body == null || world == null || world.IsDisposed)
            return;

        var scope = new WorldTaskScope(world, owner);
        var previous = _scope.Value;

        // set scope before the async state machine captures it and restore only this logical threads copy - xlinka
        _scope.Value = scope;
        try
        {
            Watch(body(), scope);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World task threw before its first suspension ({scope.Describe()}): {ex}");
        }
        finally
        {
            _scope.Value = previous;
        }
    }

    internal static void Start<T>(World? world, IWorldElement? owner, Func<T, Task>? body, T argument)
    {
        if (body == null || world == null || world.IsDisposed)
            return;

        var scope = new WorldTaskScope(world, owner);
        var previous = _scope.Value;

        _scope.Value = scope;
        try
        {
            Watch(body(argument), scope);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World task threw before its first suspension ({scope.Describe()}): {ex}");
        }
        finally
        {
            _scope.Value = previous;
        }
    }

    // faulted only. a task cancelled cos its owner went away ends Canceled, the builder maps
    // OperationCanceledException that way, normal teardown not an error
    private static void Watch(Task? task, WorldTaskScope scope)
    {
        if (task == null || task.IsCompletedSuccessfully || task.IsCanceled)
            return;

        task.ContinueWith(_reportFailure, scope, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    // dead owner, resume off the world thread, the awaiter throws and the state machine unwinds its finally blocks
    // drop the continuation and every using/finally in the task gets stranded -xlinka
    internal static void ResumeOnWorld(WorldTaskScope scope, Action continuation, bool nextUpdate)
    {
        if (!scope.IsAlive)
        {
            ResumeOnBackground(continuation);
            return;
        }

        if (nextUpdate)
            scope.World.RunOnNextUpdate(continuation);
        else
            scope.World.RunSynchronously(continuation);
    }

    internal static void ResumeOnBackground(Action continuation)
        => ThreadPool.QueueUserWorkItem(_runContinuation, continuation, preferLocal: false);

    // GetResult only, never OnCompleted, a throw out of OnCompleted hits the thread pool unhandled
    // and takes the process down. one from GetResult lands in the task -xlinka
    internal static void RequireContext(WorldTaskScope? scope, string awaitable)
    {
        if (scope == null)
        {
            throw new InvalidOperationException(
                $"await WorldContext.{awaitable}() needs a world task context. Start the task with Worker.StartTask / World.StartTask, or open one with WorldContext.Enter.");
        }
    }

    internal static void ThrowIfGone(WorldTaskScope? scope, string awaitable)
    {
        RequireContext(scope, awaitable);
        if (!scope!.IsAlive)
            throw new OperationCanceledException($"World task cancelled, its owner is gone ({scope.Describe()}).");
    }
}
