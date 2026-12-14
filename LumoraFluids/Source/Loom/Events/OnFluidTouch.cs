// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Fluids;

[Node("Physics/Fluids/On Fluid Touch", Description = "Starts flow when fluid touches the source person or object, or reports touches from a source fluid system.")]
[SourcedEvent]
public sealed class OnFluidTouch : EventNode<FluidTouched>
{
    public static void Listen(EventHearing<FluidTouched> hearing)
    {
        var world = hearing.Home?.World;
        if (world == null)
            return;
        var source = hearing.Slot;
        bool any = source == null || ReferenceEquals(source, hearing.Home) && !Bound(source);
        Action<World, FluidTouched> heard = (at, payload) =>
        {
            if (ReferenceEquals(at, world) && (any || Matches(source!, payload)))
                hearing.Raise(payload);
        };
        FluidEvents.Touched += heard;
        hearing.Until(() => FluidEvents.Touched -= heard);
    }

    private static bool Bound(Slot slot)
        => slot.GetComponent<FluidSystem>() != null || FluidScriptReach.RootOf(slot.ActiveUser) is { } root && ReferenceEquals(root.Slot, slot);

    private static bool Matches(Slot source, in FluidTouched payload)
    {
        if (source.GetComponent<FluidSystem>() != null)
            return ReferenceEquals(payload.System, source);
        if (payload.User != null && FluidScriptReach.RootOf(payload.User) is { } root && ReferenceEquals(root.Slot, source))
            return true;
        return payload.Slot != null && (ReferenceEquals(payload.Slot, source) || payload.Slot.IsDescendantOf(source));
    }
}
