// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Fluids;

// update order 1,000,000 so it lands after avatar IK, bone chains and skeleton building. late update packs the frame
// block
// background world gets no late update, 10 Hz and no physics either, so update packs too -xlinka
[ComponentCategory("Hidden")]
[DefaultUpdateOrder(1000000)]
public sealed class FluidSpaceDriver : Component
{
    private FluidSpace? Space
    {
        get
        {
            var space = FluidSpace.Find(World);
            // a stray driver like a second local slot or a copy runs nothing, one pass per world
            return space != null && ReferenceEquals(space.Driver, this) ? space : null;
        }
    }

    public override void OnUpdate(float delta)
    {
        var space = Space;
        if (space == null)
            return;
        float step = World.Time.Delta;
        space.Update(step);
        if (World.Focus == World.WorldFocus.Background)
            space.Pack(step);
    }

    public override void OnLateUpdate(float delta)
    {
        if (World.Focus == World.WorldFocus.Background)
            return;
        Space?.Pack(World.Time.Delta);
    }
}
