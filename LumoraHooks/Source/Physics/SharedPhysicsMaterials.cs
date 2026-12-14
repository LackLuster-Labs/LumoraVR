// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Helpers;

internal static class SharedPhysicsMaterials
{
    private sealed class Entry
    {
        public PhysicsMaterial Material = null!;
        public int Users;
    }

    private static readonly Dictionary<(float Friction, float Bounce), Entry> _byValues = new();

    public static bool IsPlain(float friction, float bounce) => friction == 1f && bounce == 0f;

    // refcounted, null for the plain surface (friction 1, bounce 0)
    public static PhysicsMaterial? Take(float friction, float bounce)
    {
        if (IsPlain(friction, bounce))
            return null;
        var key = (friction, bounce);
        if (!_byValues.TryGetValue(key, out var entry))
        {
            entry = new Entry { Material = new PhysicsMaterial { Friction = friction, Bounce = bounce } };
            _byValues.Add(key, entry);
        }
        entry.Users++;
        return entry.Material;
    }

    // drops one ref taken by Take
    public static void Give(float friction, float bounce)
    {
        if (IsPlain(friction, bounce))
            return;
        var key = (friction, bounce);
        if (_byValues.TryGetValue(key, out var entry) && --entry.Users <= 0)
            _byValues.Remove(key);
    }

    public static int InUse => _byValues.Count;
}
