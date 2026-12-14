// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Source.Godot.Rendering;

// Godot only prebuilds pipelines for the project settings MSAA so a mismatch compiles in the first frame shown, of
// bloody course
// setting follows the world viewport. Godot reads it every frame and rebuilds in the background -xlinka
public static class PipelineMsaa
{
    private const string Setting = "rendering/anti_aliasing/quality/msaa_3d";
    private static int _synced = -1;

    public static void Follow(Viewport? world)
    {
        if (world == null || !GodotObject.IsInstanceValid(world))
            return;
        int msaa = (int)world.Msaa3D;
        if (msaa == _synced)
            return;
        _synced = msaa;
        ProjectSettings.SetSetting(Setting, msaa);
    }
}
