// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;
using Lumora.Warden;

namespace Lumora.Core.Scripting;

// restore the graph's thread-local permission scope on the world thread after each await - xlinka
internal sealed class ScriptMethodContinuations : SynchronizationContext
{
    private readonly World _world;
    private readonly IPermissionActor _actor;

    public ScriptMethodContinuations(World world, IPermissionActor actor)
    {
        _world = world;
        _actor = actor;
    }

    public override void Post(SendOrPostCallback d, object? state)
        => _world.RunSynchronously(() =>
        {
            var outside = Current;
            SetSynchronizationContext(this);
            var mark = PermissionEngine.SetActor(_actor);
            try
            {
                d(state);
            }
            finally
            {
                PermissionEngine.Restore(mark);
                SetSynchronizationContext(outside);
            }
        });

    public override void Send(SendOrPostCallback d, object? state) => Post(d, state);

    public override SynchronizationContext CreateCopy() => this;
}
