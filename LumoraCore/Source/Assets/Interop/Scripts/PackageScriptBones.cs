// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop.Scripts;

// thumb indices start at the root rather than the metacarpal and little finger maps to pinky - xlinka
public static class PackageScriptBones
{
    private static readonly string[] Body =
    {
        "Hips", "LeftUpperLeg", "RightUpperLeg", "LeftLowerLeg", "RightLowerLeg", "LeftFoot", "RightFoot", "Spine", "Chest", "Neck",
        "Head", "LeftShoulder", "RightShoulder", "LeftUpperArm", "RightUpperArm", "LeftLowerArm", "RightLowerArm", "LeftHand", "RightHand",
        "LeftToes", "RightToes", "LeftEye", "RightEye", "Jaw",
    };

    private static readonly string[] Fingers = { "Thumb", "IndexFinger", "MiddleFinger", "RingFinger", "Pinky" };

    private static readonly string[] ThumbSegments = { "Metacarpal", "Proximal", "Distal" };

    private static readonly string[] FingerSegments = { "Proximal", "Intermediate", "Distal" };

    private const int FirstFinger = 24;
    private const int SegmentsPerHand = 15;
    private const int UpperChest = 54;

    // null for a number past the bones there are
    public static string? NodeOf(int bone)
    {
        if (bone >= 0 && bone < Body.Length)
            return Body[bone];
        if (bone == UpperChest)
            return "UpperChest";
        int finger = bone - FirstFinger;
        if (finger < 0 || finger >= SegmentsPerHand * 2)
            return null;
        string side = finger < SegmentsPerHand ? "Left" : "Right";
        finger %= SegmentsPerHand;
        int which = finger / 3, segment = finger % 3;
        return side + Fingers[which] + "_" + (which == 0 ? ThumbSegments[segment] : FingerSegments[segment]);
    }
}
