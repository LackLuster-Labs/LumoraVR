// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// run last among skeleton modifiers, place hands from the latest controller delta and solve elbows - xlinka
// preserve shoulder and bend side, fingers follow as children - xlinka
// restore the world pose after skinning - xlinka
internal sealed partial class ViewLatchHands : SkeletonModifier3D
{
    internal readonly record struct Arms(int LeftUpper, int LeftLower, int LeftHand, int RightUpper, int RightLower, int RightHand);

    private Arms _arms = new(-1, -1, -1, -1, -1, -1);
    private Transform3D _leftBase, _rightBase;
    // skeleton pose from the last finished world frame to match ViewBlend.Carried, its node may already hold the
    // open frames pose - xlinka
    private Transform3D _place;
    private bool _placed;

    // a second bone of a slot listed twice, it takes the pose the latch gave the first - xlinka
    private readonly List<(int From, int To)> _copies = new();

    public void Bind(in Arms arms, List<(int From, int To)> copies)
    {
        _arms = arms;
        _copies.Clear();
        _copies.AddRange(copies);
    }

    public override void _EnterTree() => ViewBlendBones.Follow(GetParent() as Skeleton3D);

    public override void _ExitTree() => ViewBlendBones.Follow(GetParent() as Skeleton3D, this);

    // main, a finished world frame, the hands as it left them in skeleton space
    public void TakeBase(Skeleton3D skeleton)
    {
        int count = skeleton.GetBoneCount();
        if (_arms.LeftHand >= 0 && _arms.LeftHand < count)
            _leftBase = skeleton.GetBoneGlobalPose(_arms.LeftHand);
        if (_arms.RightHand >= 0 && _arms.RightHand < count)
            _rightBase = skeleton.GetBoneGlobalPose(_arms.RightHand);
        _place = skeleton.GlobalTransform;
        _placed = true;
    }

    public override void _ProcessModificationWithDelta(double delta)
    {
        var skeleton = GetSkeleton();
        if (skeleton == null || !ViewLatch.On)
            return;
        var place = _placed ? _place : skeleton.GlobalTransform;
        var back = place.AffineInverse();
        int count = skeleton.GetBoneCount();
        if (Valid(_arms.LeftHand, count) && ViewLatch.TryWorldMove(ViewLatch.LeftHand, out var left))
            Reach(skeleton, count, _arms.LeftUpper, _arms.LeftLower, _arms.LeftHand, back * left * place * _leftBase);
        if (Valid(_arms.RightHand, count) && ViewLatch.TryWorldMove(ViewLatch.RightHand, out var right))
            Reach(skeleton, count, _arms.RightUpper, _arms.RightLower, _arms.RightHand, back * right * place * _rightBase);
        foreach (var (from, to) in _copies)
        {
            if (Valid(from, count) && Valid(to, count))
                skeleton.SetBoneGlobalPose(to, skeleton.GetBoneGlobalPose(from));
        }
    }

    private static bool Valid(int bone, int count) => bone >= 0 && bone < count;

    // skeleton space. without both arm bones only the hand moves
    private static void Reach(Skeleton3D skeleton, int count, int upper, int lower, int hand, in Transform3D target)
    {
        if (!Valid(upper, count) || !Valid(lower, count))
        {
            skeleton.SetBoneGlobalPose(hand, target);
            return;
        }
        var shoulder = skeleton.GetBoneGlobalPose(upper);
        var elbow = skeleton.GetBoneGlobalPose(lower);
        var wrist = skeleton.GetBoneGlobalPose(hand);
        if (!ArmSolve.Solve(shoulder, elbow, wrist, target, out var newShoulder, out var newElbow, out var newHand))
        {
            skeleton.SetBoneGlobalPose(hand, target);
            return;
        }
        skeleton.SetBoneGlobalPose(upper, newShoulder);
        skeleton.SetBoneGlobalPose(lower, newElbow);
        skeleton.SetBoneGlobalPose(hand, newHand);
    }
}
