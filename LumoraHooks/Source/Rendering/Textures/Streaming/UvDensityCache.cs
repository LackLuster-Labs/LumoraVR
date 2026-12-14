// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Lumora.Core.Phos;

namespace Lumora.Godot.Hooks;

// one UvDensity per loaded mesh, kept as long as the mesh is. the first ask starts the work on a worker and comes back
// not ready, later asks read it. main thread -xlinka
internal static class UvDensityCache
{
    private static readonly ConditionalWeakTable<PhosMesh, UvDensity> Known = new();

    public static UvDensity Get(PhosMesh mesh)
    {
        if (Known.TryGetValue(mesh, out var known))
            return known;
        var fresh = new UvDensity();
        Known.Add(mesh, fresh);
        System.Threading.Tasks.Task.Run(() => fresh.Work(mesh));
        return fresh;
    }
}
