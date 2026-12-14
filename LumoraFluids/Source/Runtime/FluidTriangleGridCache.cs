// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Phos;

namespace Lumora.Fluids;

// built on a worker from the immutable CPU mesh, readers need no lock once a build lands
// key = mesh object, checked against vertex and triangle counts -xlinka
public sealed class FluidTriangleGridCache
{
    public const int WarnTriangles = 1_000_000;
    // target average triangles per cell, grid sized from the mesh's count and bounds
    public const int TrianglesPerCell = 8;
    public const int MaxCellsPerAxis = 64;

    public static readonly FluidTriangleGridCache Shared = new();

    private readonly ConditionalWeakTable<PhosMesh, Task<FluidTriangleGrid>> _builds = new();
    private readonly object _lock = new();

    // null while building, and for a mesh with nothing to collide with
    public FluidTriangleGrid? Get(PhosMesh? mesh, out bool building)
    {
        building = false;
        if (mesh == null)
            return null;
        Task<FluidTriangleGrid> task;
        lock (_lock)
        {
            if (!_builds.TryGetValue(mesh, out task!) || (task.IsCompletedSuccessfully && task.Result.IsStale(mesh)))
            {
                var captured = mesh;
                task = Task.Run(() => FluidTriangleGrid.Build(captured));
                _builds.AddOrUpdate(mesh, task);
            }
        }
        if (!task.IsCompleted)
        {
            building = true;
            return null;
        }
        if (!task.IsCompletedSuccessfully)
            return null;
        return task.Result.TriangleCount > 0 ? task.Result : null;
    }
}
