// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Godot.Hooks;

// called once per physics step while a body is awake, between two steps, see JointLinks.StepOn
internal interface IBodyStep
{
    void Step();
}
