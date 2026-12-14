// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Source.Godot.Bootstrap;

// lend Godots main-thread role for each world-frame slice and return it at every park - xlinka
// server calls run directly while the role is held instead of queueing to waiting main - xlinka
// without role support the world stays on main - xlinka
internal static class WorldThreadGlue
{
    // main thread
    public static WorldStepper? Create() => WorldStepper.TryCreate(GodotMainRole.Create());
}
