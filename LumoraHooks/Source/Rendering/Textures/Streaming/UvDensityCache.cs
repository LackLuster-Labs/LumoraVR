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
        => Known.TryGetValue(mesh, out var known) ? known : Start(mesh);

    // the worker's closure lives here: inside Get the compiler built it on every call, the hits too, and streaming
    // asks for every drawn submesh each frame, 68 MB of garbage a minute and a half in one world -xlinka
    private static UvDensity Start(PhosMesh mesh)
    {
        var fresh = new UvDensity();
        Known.Add(mesh, fresh);
        System.Threading.Tasks.Task.Run(() => fresh.Work(mesh));
        return fresh;
    }
}
