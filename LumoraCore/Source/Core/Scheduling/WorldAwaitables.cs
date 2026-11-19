// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Core;

// INotifyCompletion preserves ExecutionContext and task scope across pool hops unlike the critical path - xlinka

public readonly struct ToWorldAwaitable : INotifyCompletion
{
    private readonly WorldTaskScope? _scope;

    internal ToWorldAwaitable(WorldTaskScope? scope)
    {
        _scope = scope;
    }

    public ToWorldAwaitable GetAwaiter() => this;

    // world thread outside an update still queues, or its writes race the sync thread's hold
    // dead owner still reported through GetResult below
    public bool IsCompleted => _scope != null && _scope.World.IsInsideWorldHold;

    // a missing context is reported from GetResult not here. a throw out of OnCompleted escapes the state machine and
    // kills the process from the pool
    // so the continuation goes to the pool and faults properly there -xlinka
    public void OnCompleted(Action continuation)
    {
        if (_scope == null)
        {
            WorldContext.ResumeOnBackground(continuation);
            return;
        }

        WorldContext.ResumeOnWorld(_scope, continuation, nextUpdate: false);
    }

    public void GetResult() => WorldContext.ThrowIfGone(_scope, "ToWorld");
}

public readonly struct ToBackgroundAwaitable : INotifyCompletion
{
    private readonly WorldTaskScope? _scope;

    internal ToBackgroundAwaitable(WorldTaskScope? scope)
    {
        _scope = scope;
    }

    public ToBackgroundAwaitable GetAwaiter() => this;

    // skip the hop only when PROVABLY off the world thread. before the first update the thread id is unknown,
    // guessing wrong puts blocking file I/O on the update loop
    public bool IsCompleted
        => _scope != null && _scope.World.WorldThreadId != 0 && !_scope.World.IsOnWorldThread;

    public void OnCompleted(Action continuation) => WorldContext.ResumeOnBackground(continuation);

    public void GetResult() => WorldContext.RequireContext(_scope, "ToBackground");
}

public readonly struct NextUpdateAwaitable : INotifyCompletion
{
    private readonly WorldTaskScope? _scope;

    internal NextUpdateAwaitable(WorldTaskScope? scope)
    {
        _scope = scope;
    }

    public NextUpdateAwaitable GetAwaiter() => this;

    // never inline, waiting a frame is the whole point
    public bool IsCompleted => false;

    public void OnCompleted(Action continuation)
    {
        if (_scope == null)
        {
            WorldContext.ResumeOnBackground(continuation);
            return;
        }

        WorldContext.ResumeOnWorld(_scope, continuation, nextUpdate: true);
    }

    public void GetResult() => WorldContext.ThrowIfGone(_scope, "NextUpdate");
}
