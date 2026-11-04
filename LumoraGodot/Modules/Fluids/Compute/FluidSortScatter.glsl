// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

// Arg selects the slot counter. Sort dispatches over capacity because current indirect arguments do not exist yet.
// Workgroup 0/thread 0 publishes counts, block starts, dispatch arguments and the free-stack base.

// HACKHACK godot only hashes this file not its includes, so an include change recompiles sod all till this stamp
// changes
// include stamp 1

#[compute]
#version 450

#include "Include/FluidLayout.glsli"
#include "Include/FluidKernels.glsli"

layout(local_size_x = FLUID_GROUP_SIZE, local_size_y = 1, local_size_z = 1) in;

FLUID_DECLARE_PA
FLUID_DECLARE_PB
FLUID_DECLARE_IDA
FLUID_DECLARE_IDB
FLUID_DECLARE_GRID
FLUID_DECLARE_KEYS
FLUID_DECLARE_CURSOR
FLUID_DECLARE_HEADER
FLUID_DECLARE_COUNTERS
FLUID_DECLARE_ARGS
FLUID_DECLARE_PUSH

shared uint sBlockStart[512];

uint groupsFor(uint n)
{
    return (n + FLUID_GROUP_SIZE - 1u) / FLUID_GROUP_SIZE;
}

void main()
{
    uint t = gl_LocalInvocationIndex;
    uint i = gl_GlobalInvocationID.x;
    uint tableSize = hdr.h.gridSize;
    uint cells = fluidGridCells(tableSize);
    uint blocks = min(fluidScanBlocks(tableSize), 512u);
    if (t == 0u)
    {
        uint run = 0u;
        for (uint b = 0u; b < blocks; b++)
        {
            sBlockStart[b] = run;
            run += grid.c[cells + b].count;
        }
    }
    barrier();

    if (gl_WorkGroupID.x == 0u && t == 0u)
    {
        for (uint b = 0u; b < blocks; b++)
            grid.c[cells + b].start = sBlockStart[b];
        uint dead = 2u * tableSize;
        uint awake = sBlockStart[tableSize / FLUID_SCAN_BLOCK] + grid.c[tableSize].start;
        uint live = sBlockStart[dead / FLUID_SCAN_BLOCK] + grid.c[dead].start;
        uint deadCount = grid.c[dead].count;
        awake = min(awake, hdr.h.awakeCapacity);
        counters.v[FLUID_C_LIVE] = live;
        counters.v[FLUID_C_AWAKE] = awake;
        counters.v[FLUID_C_DEAD] = deadCount;
        if (pc.c.pass == 0u)
        {
            counters.v[FLUID_C_FREE_BASE] = counters.v[FLUID_C_FREE];
            counters.v[FLUID_C_FREE] = counters.v[FLUID_C_FREE] + deadCount;
        }
        args.v[FLUID_ARGS_LIVE] = groupsFor(live);
        args.v[FLUID_ARGS_LIVE + 1u] = 1u;
        args.v[FLUID_ARGS_LIVE + 2u] = 1u;
        args.v[FLUID_ARGS_AWAKE] = groupsFor(awake);
        args.v[FLUID_ARGS_AWAKE + 1u] = 1u;
        args.v[FLUID_ARGS_AWAKE + 2u] = 1u;
        args.v[FLUID_ARGS_AWAKE_LANES] = groupsFor(awake * FLUID_LANES);
        args.v[FLUID_ARGS_AWAKE_LANES + 1u] = 1u;
        args.v[FLUID_ARGS_AWAKE_LANES + 2u] = 1u;
    }

    uint n = counters.v[pc.c.arg];
    if (i >= n)
        return;
    uint key = keys.v[i];
    uint slot = sBlockStart[key / FLUID_SCAN_BLOCK] + grid.c[key].start + atomicAdd(cursor.v[key], 1u);
    pb.p[slot] = pa.p[i];
    idB.v[slot] = idA.v[i];
}
