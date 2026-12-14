// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;

namespace Lumora.Core;

// resume world-frame awaits on main between frames so continuations cannot mutate during a world update - xlinka
internal sealed class WorldStepContext : SynchronizationContext
{
    private readonly WorldStepper _stepper;

    public WorldStepContext(WorldStepper stepper) => _stepper = stepper;

    public override void Post(SendOrPostCallback callback, object? state) => _stepper.Post(() => callback(state));

    public override void Send(SendOrPostCallback callback, object? state) => WorldStepper.RunOnMain(() => callback(state));

    public override SynchronizationContext CreateCopy() => this;
}
