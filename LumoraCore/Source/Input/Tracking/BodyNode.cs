// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public enum BodyNode
{
    NONE = 0,
    Root = 1,
    View = 2,
    LeftController = 3,
    RightController = 4,
    Hips = 5,
    Spine = 6,
    Chest = 7,
    UpperChest = 8,
    Neck = 9,
    Head = 10,
    Jaw = 11,
    LeftEye = 12,
    RightEye = 13,
    LeftShoulder = 14,
    LeftUpperArm = 15,
    LeftLowerArm = 16,
    LeftHand = 17,
    LeftPalm = 18,
    LeftThumb_Metacarpal = 19,
    LeftThumb_Proximal = 20,
    LeftThumb_Distal = 21,
    LeftThumb_Tip = 22,
    LeftIndexFinger_Metacarpal = 23,
    LeftIndexFinger_Proximal = 24,
    LeftIndexFinger_Intermediate = 25,
    LeftIndexFinger_Distal = 26,
    LeftIndexFinger_Tip = 27,
    LeftMiddleFinger_Metacarpal = 28,
    LeftMiddleFinger_Proximal = 29,
    LeftMiddleFinger_Intermediate = 30,
    LeftMiddleFinger_Distal = 31,
    LeftMiddleFinger_Tip = 32,
    LeftRingFinger_Metacarpal = 33,
    LeftRingFinger_Proximal = 34,
    LeftRingFinger_Intermediate = 35,
    LeftRingFinger_Distal = 36,
    LeftRingFinger_Tip = 37,
    LeftPinky_Metacarpal = 38,
    LeftPinky_Proximal = 39,
    LeftPinky_Intermediate = 40,
    LeftPinky_Distal = 41,
    LeftPinky_Tip = 42,
    RightShoulder = 43,
    RightUpperArm = 44,
    RightLowerArm = 45,
    RightHand = 46,
    RightPalm = 47,
    RightThumb_Metacarpal = 48,
    RightThumb_Proximal = 49,
    RightThumb_Distal = 50,
    RightThumb_Tip = 51,
    RightIndexFinger_Metacarpal = 52,
    RightIndexFinger_Proximal = 53,
    RightIndexFinger_Intermediate = 54,
    RightIndexFinger_Distal = 55,
    RightIndexFinger_Tip = 56,
    RightMiddleFinger_Metacarpal = 57,
    RightMiddleFinger_Proximal = 58,
    RightMiddleFinger_Intermediate = 59,
    RightMiddleFinger_Distal = 60,
    RightMiddleFinger_Tip = 61,
    RightRingFinger_Metacarpal = 62,
    RightRingFinger_Proximal = 63,
    RightRingFinger_Intermediate = 64,
    RightRingFinger_Distal = 65,
    RightRingFinger_Tip = 66,
    RightPinky_Metacarpal = 67,
    RightPinky_Proximal = 68,
    RightPinky_Intermediate = 69,
    RightPinky_Distal = 70,
    RightPinky_Tip = 71,
    LeftUpperLeg = 72,
    LeftLowerLeg = 73,
    LeftFoot = 74,
    LeftToes = 75,
    RightUpperLeg = 76,
    RightLowerLeg = 77,
    RightFoot = 78,
    RightToes = 79,
    END = 80,

    LEFT_FINGER_START = 19,
    LEFT_FINGER_END = 42,
    RIGHT_FINGER_START = 48,
    RIGHT_FINGER_END = 71
}

public enum FingerType
{
    Thumb = 0,
    Index = 1,
    Middle = 2,
    Ring = 3,
    Pinky = 4
}

public enum FingerSegmentType
{
    Metacarpal = 0,
    Proximal = 1,
    Intermediate = 2,
    Distal = 3,
    Tip = 4
}

public enum Chirality
{
    None = 0,
    Left = 1,
    Right = 2
}

public static class BodyNodeExtensions
{
    public static bool IsHand(this BodyNode node)
    {
        return node == BodyNode.LeftHand || node == BodyNode.RightHand;
    }

    public static bool IsController(this BodyNode node)
    {
        return node == BodyNode.LeftController || node == BodyNode.RightController;
    }

    public static bool IsFoot(this BodyNode node)
    {
        return node == BodyNode.LeftFoot || node == BodyNode.RightFoot;
    }

    public static bool IsFinger(this BodyNode node)
    {
        return (node >= BodyNode.LEFT_FINGER_START && node <= BodyNode.LEFT_FINGER_END) ||
               (node >= BodyNode.RIGHT_FINGER_START && node <= BodyNode.RIGHT_FINGER_END);
    }

    public static Chirality GetChirality(this BodyNode node)
    {
        if (node == BodyNode.LeftController || node == BodyNode.LeftEye ||
            (node >= BodyNode.LeftShoulder && node <= BodyNode.LeftPinky_Tip) ||
            (node >= BodyNode.LeftUpperLeg && node <= BodyNode.LeftToes))
            return Chirality.Left;

        if (node == BodyNode.RightController || node == BodyNode.RightEye ||
            (node >= BodyNode.RightShoulder && node <= BodyNode.RightPinky_Tip) ||
            (node >= BodyNode.RightUpperLeg && node <= BodyNode.RightToes))
            return Chirality.Right;

        return Chirality.None;
    }

    public static BodyNode GetRightSide(this BodyNode node)
    {
        if (node == BodyNode.LeftController) return BodyNode.RightController;

        if (node == BodyNode.LeftEye) return BodyNode.RightEye;

        // arm and fingers, 14-42 -> 43-71
        if (node >= BodyNode.LeftShoulder && node <= BodyNode.LeftPinky_Tip)
            return (BodyNode)((int)node + 29); // offset is 43 - 14 = 29

        // legs, 72-75 -> 76-79
        if (node >= BodyNode.LeftUpperLeg && node <= BodyNode.LeftToes)
            return (BodyNode)((int)node + 4);

        return node;
    }

    public static BodyNode GetSide(this BodyNode node, Chirality chirality)
    {
        if (chirality == Chirality.Right)
            return node.GetRightSide();
        return node;
    }

    public static FingerType GetFingerType(this BodyNode node)
    {
        if (!node.IsFinger())
            return FingerType.Thumb;

        int fingerIndex;
        if (node >= BodyNode.RIGHT_FINGER_START)
            fingerIndex = (int)node - (int)BodyNode.RIGHT_FINGER_START;
        else
            fingerIndex = (int)node - (int)BodyNode.LEFT_FINGER_START;

        // each finger has 5 segments Metacarpal -> Tip except thumb which has 4
        // Thumb: 0-3, Index: 4-8, Middle: 9-13, Ring: 14-18, Pinky: 19-23
        if (fingerIndex < 4) return FingerType.Thumb;
        if (fingerIndex < 9) return FingerType.Index;
        if (fingerIndex < 14) return FingerType.Middle;
        if (fingerIndex < 19) return FingerType.Ring;
        return FingerType.Pinky;
    }

    public static FingerSegmentType GetFingerSegmentType(this BodyNode node)
    {
        if (!node.IsFinger())
            return FingerSegmentType.Proximal;

        int fingerIndex;
        if (node >= BodyNode.RIGHT_FINGER_START)
            fingerIndex = (int)node - (int)BodyNode.RIGHT_FINGER_START;
        else
            fingerIndex = (int)node - (int)BodyNode.LEFT_FINGER_START;

        // thumb has 4 segments, no intermediate
        if (fingerIndex < 4)
        {
            // BodyNode has distal and tip right after proximal, FingerSegmentType reserves an intermediate slot. keep
            // this the inverse of ComposeFinger
            return (FingerSegmentType)(fingerIndex >= 2 ? fingerIndex + 1 : fingerIndex);
        }

        // other fingers have 5 segments
        int segmentInFinger = (fingerIndex - 4) % 5;
        return (FingerSegmentType)segmentInFinger;
    }

    // index inside one hands 24-node run, Thumb_Metacarpal .. Pinky_Tip, -1 otherwise
    public static int GetFingerSegmentIndex(this BodyNode node)
    {
        if (node >= BodyNode.LEFT_FINGER_START && node <= BodyNode.LEFT_FINGER_END)
            return (int)node - (int)BodyNode.LEFT_FINGER_START;
        if (node >= BodyNode.RIGHT_FINGER_START && node <= BodyNode.RIGHT_FINGER_END)
            return (int)node - (int)BodyNode.RIGHT_FINGER_START;
        return -1;
    }

    public static bool IsValidFinger(this FingerType finger, FingerSegmentType segment)
        => finger != FingerType.Thumb || segment != FingerSegmentType.Intermediate;

    public static BodyNode FirstFingerNode(this Chirality chirality)
        => chirality == Chirality.Right ? BodyNode.RIGHT_FINGER_START : BodyNode.LEFT_FINGER_START;

    public static BodyNode PalmNode(this Chirality chirality)
        => chirality == Chirality.Right ? BodyNode.RightPalm : BodyNode.LeftPalm;

    public static BodyNode HandNode(this Chirality chirality)
        => chirality == Chirality.Right ? BodyNode.RightHand : BodyNode.LeftHand;

    public static BodyNode ControllerNode(this Chirality chirality)
        => chirality == Chirality.Right ? BodyNode.RightController : BodyNode.LeftController;

    public static BodyNode ComposeFinger(this FingerType finger, FingerSegmentType segment, Chirality chirality)
    {
        int baseOffset;

        switch (finger)
        {
            case FingerType.Thumb:
                baseOffset = 0;
                break;
            case FingerType.Index:
                baseOffset = 4; // after 4 thumb segments
                break;
            case FingerType.Middle:
                baseOffset = 9; // after 4 thumb + 5 index
                break;
            case FingerType.Ring:
                baseOffset = 14; // after 4 thumb + 5 index + 5 middle
                break;
            case FingerType.Pinky:
            default:
                baseOffset = 19; // after 4 thumb + 5 index + 5 middle + 5 ring
                break;
        }

        int segmentOffset = (int)segment;

        // thumb has no intermediate so its 4 segments pack Metacarpal(0), Proximal(1), Distal(2), Tip(3)
        // collapse the gap the missing Intermediate leaves, Distal 3 -> 2, Tip 4 -> 3
        if (finger == FingerType.Thumb && segment >= FingerSegmentType.Intermediate)
        {
            segmentOffset = segment switch
            {
                FingerSegmentType.Intermediate => (int)FingerSegmentType.Distal - 1, // map to thumb Distal slot
                FingerSegmentType.Distal => (int)FingerSegmentType.Distal - 1,
                _ => (int)FingerSegmentType.Tip - 1,                                  // Tip -> 3
            };
        }

        int nodeValue = baseOffset + segmentOffset;

        if (chirality == Chirality.Right)
            nodeValue += (int)BodyNode.RIGHT_FINGER_START;
        else
            nodeValue += (int)BodyNode.LEFT_FINGER_START;

        return (BodyNode)nodeValue;
    }
}
