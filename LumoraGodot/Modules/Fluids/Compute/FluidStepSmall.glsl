// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

// Unused by the solver; retained for possible single-workgroup tile-GPU simulation.

// HACKHACK godot only hashes this file not its includes, so an include change recompiles fuck all till this stamp
// changes
// include stamp 1

#[compute]
#version 450

#include "Include/FluidLayout.glsli"

layout(local_size_x = FLUID_GROUP_SIZE, local_size_y = 1, local_size_z = 1) in;

void main()
{
}
