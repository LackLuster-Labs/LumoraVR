// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Numerics;

namespace Lumora.Core.Input;

// head-local eye data uses -Z forward and unread channels retain their last value - xlinka
public struct EyeReading
{
    public Vector3 LeftGaze;
    public Vector3 RightGaze;
    public Vector3 CombinedGaze;
    public float LeftOpenness;
    public float RightOpenness;
    public float PupilDilation;
    public float LeftWiden;
    public float RightWiden;
    public float LeftSqueeze;
    public float RightSqueeze;
    public float LeftFrown;
    public float RightFrown;
    // metres from between the eyes to what they look at, 0 when the source can't tell - xlinka
    public float FocusDistance;

    public static EyeReading Open => new() { LeftOpenness = 1f, RightOpenness = 1f };
}
