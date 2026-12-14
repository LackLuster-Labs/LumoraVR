// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Rig;

// RigSchedule orders by read/write dependencies. Every rest pass completes before any solve step.
public interface IRigStep
{
    Slot Slot { get; }

    bool IsDestroyed { get; }

    // runs this frame
    bool RigLive { get; }

    // changes when what it reads changes, a source weighted in or out. the order is worked out again then
    int RigShape => 0;

    void RigLinks(RigLinks links);

    // back to the stored pose before anything solves
    void RigRest();

    void RigStep(float delta);
}
