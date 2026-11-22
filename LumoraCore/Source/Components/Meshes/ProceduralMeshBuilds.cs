// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components.Meshes;

// builds a worlds change pass handed to the pool, taken back in its frame pass after every change of the frame has
// started its build and before moved-slot events and hooks read a mesh
internal sealed class ProceduralMeshBuilds
{
    private static readonly ConditionalWeakTable<World, ProceduralMeshBuilds> ByWorld = new();
    private static readonly ConditionalWeakTable<World, ProceduralMeshBuilds>.CreateValueCallback Attach = AttachTo;

    private readonly List<ProceduralMesh> _running = new();

    public static void Track(World world, ProceduralMesh mesh) => ByWorld.GetValue(world, Attach)._running.Add(mesh);

    private static ProceduralMeshBuilds AttachTo(World world)
    {
        var builds = new ProceduralMeshBuilds();
        world.AddFramePass(builds.FinishAll);
        return builds;
    }

    private void FinishAll()
    {
        // a finished mesh's listeners may start another build, which joins this list and is taken back here too
        for (int i = 0; i < _running.Count; i++)
        {
            try
            {
                _running[i].FinishBuild();
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"ProceduralMeshBuilds: finishing {_running[i].GetType().Name} failed: {ex.Message}");
            }
        }
        _running.Clear();
    }
}
