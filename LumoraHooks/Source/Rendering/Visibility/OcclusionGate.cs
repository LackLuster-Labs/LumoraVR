// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Helpers;

// Enable occlusion only while an occluder exists; empty scenes still incur ray tests otherwise. Exclude XR because Godot's shared eye test can wrongly cull one eye. - xlinka
internal static class OcclusionGate
{
    private static int _occluders;
    private static int _version;
    private static bool _watching;

    // main thread, every count change and view switch happens there
    public static bool Active => _occluders > 0;

    // bumps when Active flips, views holding a setting compare it
    public static int Version => _version;

    public static void Added()
    {
        if (++_occluders == 1)
            Flipped();
    }

    public static void Removed()
    {
        if (_occluders <= 0)
            return;
        if (--_occluders == 0)
            Flipped();
    }

    private static void Flipped()
    {
        _version++;
        ApplyWindow();
        if (Active && !_watching && global::Godot.Engine.GetMainLoop() is SceneTree tree)
        {
            _watching = true;
            tree.ProcessFrame += Watch;
        }
    }

    // the window can go into a headset and back while occluders exist, two property reads a frame and only then
    private static void Watch()
    {
        if (!Active && global::Godot.Engine.GetMainLoop() is SceneTree tree)
        {
            tree.ProcessFrame -= Watch;
            _watching = false;
        }
        ApplyWindow();
    }

    private static void ApplyWindow()
    {
        var window = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root;
        if (window == null || !GodotObject.IsInstanceValid(window))
            return;
        bool on = Active && !window.UseXR;
        if (window.UseOcclusionCulling != on)
            window.UseOcclusionCulling = on;
    }
}
