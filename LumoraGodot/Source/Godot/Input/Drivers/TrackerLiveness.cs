// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Source.Godot.Input.Drivers;

// a role tracker is worn once the runtime has really located it, never on a profile alone. every role starts on
// the none placeholder and some runtimes name the tracker profile on every role, worn or not, which hands you 16
// ghost pucks, Camera and Keyboard included - xlinka
public static class TrackerLiveness
{
    public const string NoProfile = "/interaction_profiles/none";

    public static bool ProfileBound(string? profile)
        => !string.IsNullOrEmpty(profile) && !string.Equals(profile, NoProfile, StringComparison.Ordinal);

    // tracked is the runtime's own fix. a pose it only guessed, or one parked exactly on the origin, is what an unworn
    // role hands over
    public static bool PoseIsReal(bool hasTrackingData, bool tracked, float x, float y, float z)
        => hasTrackingData && tracked && (x != 0f || y != 0f || z != 0f)
           && float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
}
