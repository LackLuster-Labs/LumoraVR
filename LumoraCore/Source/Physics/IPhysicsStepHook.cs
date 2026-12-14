// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Physics;

// once a frame, before scripts and components
public interface IPhysicsStepHook
{
    void StepBodies();
}
