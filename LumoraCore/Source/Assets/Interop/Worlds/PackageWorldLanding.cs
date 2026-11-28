// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop;

internal static class PackageWorldLanding
{
    private static readonly HashSet<string> WorldTypes = new(StringComparer.Ordinal)
    {
        "SimpleUserSpawn",
        "Skybox",
        "AmbientLightSH2",
    };

    public static bool IsWorld(IReadOnlyList<string> typeNames)
    {
        foreach (var name in typeNames)
        {
            if (WorldTypes.Contains(PackageTypeMap.SimpleName(name)))
                return true;
        }
        return false;
    }

    public static void Land(Slot root, Slot anchor)
    {
        var feet = anchor.World?.LocalUser?.Root?.Slot.GlobalPosition;
        if (feet is { } floor && !anchor.IsDestroyed)
        {
            var at = anchor.GlobalPosition;
            anchor.GlobalPosition = new float3(at.x, floor.y, at.z);
        }
        Logger.Debug($"Package import: a world, so its root keeps {root.LocalPosition.Value} and its origin lands on the floor under the anchor.");

        // StaticOccluders starts off, 0.45 ms a frame on a four-thread machine for fuck all gain, none on a desktop either
        if (!root.IsDestroyed && root.GetComponent<Components.StaticOccluders>() == null)
            root.AttachComponent<Components.StaticOccluders>().Enabled.Value = false;
    }
}
