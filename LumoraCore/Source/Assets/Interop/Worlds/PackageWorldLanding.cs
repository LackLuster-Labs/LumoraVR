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

        // a world only travels as a package inside something grabbable, saved with its root as the handle. left on, every
        // part with no grabbable of its own climbs to the root and a grab carries off the whole world. tools that pick the
        // nearest grabbable as the object would take the whole world too -xlinka
        if (!root.IsDestroyed)
        {
            int carriers = 0;
            foreach (var handle in new List<Components.Grabbable>(root.GetComponents<Components.Grabbable>()))
            {
                handle.Destroy();
                carriers++;
            }
            if (carriers > 0)
                Logger.Debug($"Package import: took the grabbable off the world's root ({carriers}), the world is not an object to pick up.");
        }

        // StaticOccluders starts off, 0.45 ms a frame on a four-thread machine for fuck all gain, none on a desktop either
        if (!root.IsDestroyed && root.GetComponent<Components.StaticOccluders>() == null)
            root.AttachComponent<Components.StaticOccluders>().Enabled.Value = false;
    }
}
