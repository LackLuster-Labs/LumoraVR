// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Fluids;

[Node("Physics/Fluids/On Fluid Released", Description = "Reports fluid leaving a person or being picked up by them, such as pouring, dripping or scooping.")]
public sealed class OnFluidReleased : EventNode<FluidReleased>
{
    public static void Listen(EventHearing<FluidReleased> hearing)
    {
        var world = hearing.Home?.World;
        if (world == null)
            return;
        Action<World, FluidReleased> heard = (at, payload) =>
        {
            if (ReferenceEquals(at, world))
                hearing.Raise(payload);
        };
        FluidEvents.Released += heard;
        hearing.Until(() => FluidEvents.Released -= heard);
    }
}
