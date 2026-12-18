// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// off the root slot cos World.Configuration attaches the settings on the host. none yet reads as allowed -xlinka
public static class WorldCameraRules
{
    public static bool AllowsThirdPerson(World? world)
        => Settings(world) is not { } settings || settings.AllowThirdPersonCamera.Value;

    public static bool AllowsFreeCamera(World? world)
        => Settings(world) is not { } settings || settings.AllowFreeCamera.Value;

    private static WorldSettings? Settings(World? world)
        => world?.RootSlot?.GetComponent<WorldSettings>() is { IsDestroyed: false } settings ? settings : null;
}
