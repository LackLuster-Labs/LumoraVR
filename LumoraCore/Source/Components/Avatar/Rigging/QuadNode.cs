// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// four-legged bone keys apart from BodyNode, BodyNode.END is a live array bound in InputInterface and AvatarIK
// values after END get dropped by the guards, values before END renumber and orphan saved rigs
// renumber freely, never rename once shipped. saves store "FrontLeftPaw", Enum.Parse throws, whole fucking load fails -xlinka
public enum QuadNode
{
    NONE = 0,

    Root,
    Pelvis,
    Spine0,
    Spine1,
    Spine2,
    Spine3,
    Chest,
    Neck0,
    Neck1,
    Neck2,
    Head,
    Jaw,

    // descent order. optional = Scapula, Cannon, Toe. required for a limb to solve = Upper, Lower, Paw
    FrontLeftScapula,
    FrontLeftUpper,
    FrontLeftLower,
    FrontLeftCannon,
    FrontLeftPaw,
    FrontLeftToe,

    FrontRightScapula,
    FrontRightUpper,
    FrontRightLower,
    FrontRightCannon,
    FrontRightPaw,
    FrontRightToe,

    RearLeftScapula,
    RearLeftUpper,
    RearLeftLower,
    RearLeftCannon,
    RearLeftPaw,
    RearLeftToe,

    RearRightScapula,
    RearRightUpper,
    RearRightLower,
    RearRightCannon,
    RearRightPaw,
    RearRightToe,

    Tail0,
    Tail1,
    Tail2,
    Tail3,
    Tail4,
    Tail5,
    Tail6,
    Tail7,
}

public enum QuadLimbId
{
    FrontLeft = 0,
    FrontRight = 1,
    RearLeft = 2,
    RearRight = 3,
}

public static class QuadLimb
{
    public const int Count = 4;

    public static bool IsFront(QuadLimbId id) => id <= QuadLimbId.FrontRight;

    public static bool IsLeft(QuadLimbId id) => id == QuadLimbId.FrontLeft || id == QuadLimbId.RearLeft;

    // opposite corner limb, swings with this one in a trot
    public static QuadLimbId Diagonal(QuadLimbId id) => id switch
    {
        QuadLimbId.FrontLeft => QuadLimbId.RearRight,
        QuadLimbId.FrontRight => QuadLimbId.RearLeft,
        QuadLimbId.RearLeft => QuadLimbId.FrontRight,
        _ => QuadLimbId.FrontLeft,
    };

    // limbs first QuadNode, Scapula. the six segments are contiguous in descent order, segment = base + offset
    public static QuadNode Base(QuadLimbId id) => id switch
    {
        QuadLimbId.FrontLeft => QuadNode.FrontLeftScapula,
        QuadLimbId.FrontRight => QuadNode.FrontRightScapula,
        QuadLimbId.RearLeft => QuadNode.RearLeftScapula,
        _ => QuadNode.RearRightScapula,
    };

    public const int SegmentsPerLimb = 6;

    public const int SegScapula = 0;
    public const int SegUpper = 1;
    public const int SegLower = 2;
    public const int SegCannon = 3;
    public const int SegPaw = 4;
    public const int SegToe = 5;

    // one of the 24 limb segments, not spine/head/tail/root
    // the tagged anatomy rule only applies to limbs: body bones stay open to untagged names so a rig with no author
    // tags still works
    public static bool IsLimbNode(QuadNode node)
        => node >= QuadNode.FrontLeftScapula && node <= QuadNode.RearRightToe;

    public static QuadNode Segment(QuadLimbId id, int segment)
        => (QuadNode)((int)Base(id) + segment);

    // only meaningful when IsLimbNode(node)
    public static QuadLimbId LimbOf(QuadNode node)
        => (QuadLimbId)(((int)node - (int)QuadNode.FrontLeftScapula) / SegmentsPerLimb);

    public static string Name(QuadLimbId id) => id switch
    {
        QuadLimbId.FrontLeft => "FrontLeft",
        QuadLimbId.FrontRight => "FrontRight",
        QuadLimbId.RearLeft => "RearLeft",
        _ => "RearRight",
    };
}
