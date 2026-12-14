// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Scripting;

// weak handles let closed worlds be collected; one handle per world preserves equality - xlinka
public sealed class ScriptWorld
{
    private static readonly ConditionalWeakTable<World, ScriptWorld> _handles = new();

    private readonly WeakReference<World> _world;

    private ScriptWorld(World world)
    {
        _world = new WeakReference<World>(world);
    }

    public static ScriptWorld? Of(World? world)
        => world == null || world.IsDestroyed ? null : _handles.GetValue(world, static made => new ScriptWorld(made));

    // null once the world closed
    public World? World => _world.TryGetTarget(out var world) && !world.IsDestroyed ? world : null;

    public bool IsGone => World == null;

    public override string ToString() => World is { } world ? Management.WorldManager.DisplayName(world) : "(closed)";
}
