// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

// measured off the skeletons rest pose so a giant and a doll both get parts that fit
// LIMITS: a ball joint swings around the middle of what that joint does on a person and not around the rest pose, rest
// arms stick straight out but their middle is forward and down. elbows and knees are hinges that fold one way - xlinka
public static class RagdollBuilder
{
    private const float Degrees = 180f / MathF.PI;

    private sealed class Part
    {
        public string Name = string.Empty;
        public Slot Bone = null!;
        public Slot Slot = null!;
        public RigidBody Body = null!;
        // world space unit vector along the bone
        public float3 Way;
        public float Length;
        public float Share;
    }

    private sealed class Build
    {
        public Slot Holder = null!;
        public Ragdoll Doll = null!;
        public RagdollRest Rest = null!;
        public float3 Up, Right, Front;
        public float Height;
        public float Scale;
        public readonly List<Part> Parts = new();
    }

    public static Ragdoll? Of(Slot? model)
    {
        if (model == null || model.IsDestroyed)
            return null;
        foreach (var child in model.Children)
        {
            if (child.GetComponent<Ragdoll>() is { IsDestroyed: false } doll)
                return doll;
        }
        return null;
    }

    // why it cant be done, null when it can
    public static LocaleText? Refusal(HumanoidRig? rig)
    {
        if (rig?.Slot is not { IsDestroyed: false })
            return RagdollLocale.NoSkeleton;
        foreach (var node in new[]
                 {
                     BodyNode.Hips, BodyNode.Head, BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.RightUpperLeg, BodyNode.RightLowerLeg,
                     BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.RightUpperArm, BodyNode.RightLowerArm,
                 })
        {
            if (rig.TryGetBone(node) is not { IsDestroyed: false })
                return RagdollLocale.NoSkeleton;
        }
        if (rig.Slot.GetComponent<AvatarForm>() is { IsDestroyed: false, IsEquipped: true } || (rig.Slot.ActiveUserRoot != null && !InMyHand(rig.Slot)))
            return RagdollLocale.Worn;
        // a body carrying the whole model would drag the parts along under it
        if (rig.Slot.GetComponent<RigidBody>() is { IsDestroyed: false })
            return RagdollLocale.HasBody;
        return null;
    }

    private static bool InMyHand(Slot model)
    {
        for (var slot = model; slot != null && !slot.IsRootSlot; slot = slot.Parent)
        {
            if (slot.GetComponent<Grabbable>() is { Grabber: { } hand })
                return ReferenceEquals(hand.OwningUser, model.World?.LocalUser);
        }
        return false;
    }

    public static Ragdoll? Make(HumanoidRig rig)
    {
        if (Refusal(rig) != null || Of(rig.Slot) != null)
            return null;
        var model = rig.Slot;
        var build = new Build { Rest = new RagdollRest(model) };
        float3 At(BodyNode node) => build.Rest.Position(rig.TryGetBone(node));
        Slot? Bone(BodyNode node) => rig.TryGetBone(node) is { IsDestroyed: false } bone ? bone : null;

        var hips = At(BodyNode.Hips);
        var head = At(BodyNode.Head);
        build.Up = Safe(head - hips, float3.Up);
        var across = At(BodyNode.RightUpperLeg) - At(BodyNode.LeftUpperLeg);
        build.Right = Safe(across - build.Up * float3.Dot(across, build.Up), float3.Right);
        build.Front = float3.Cross(build.Up, build.Right).Normalized;
        // toes always point forward, so if the skeletons left and right are mixed up this flips Front back and the knees still
        // bend the right way
        var toes = Toes(build.Rest, Bone(BodyNode.LeftFoot), Bone(BodyNode.LeftToes)) + Toes(build.Rest, Bone(BodyNode.RightFoot), Bone(BodyNode.RightToes));
        if (float3.Dot(toes, build.Front) < -0.2f * toes.Length)
            build.Front = -build.Front;

        float leg = (Length(At(BodyNode.LeftUpperLeg), At(BodyNode.LeftLowerLeg)) + Length(At(BodyNode.RightUpperLeg), At(BodyNode.RightLowerLeg))) * 0.5f;
        float shin = (Shin(build, Bone(BodyNode.LeftLowerLeg)!, Bone(BodyNode.LeftFoot), leg) + Shin(build, Bone(BodyNode.RightLowerLeg)!, Bone(BodyNode.RightFoot), leg)) * 0.5f;
        float trunk = Length(hips, head);
        // ankles stand about 4 % up and the crown sits about 12 % over the head bone
        build.Height = MathF.Max(1e-3f, (leg + shin + trunk) * 1.18f);

        build.Holder = model.AddSlot("Ragdoll");
        build.Doll = build.Holder.AttachComponent<Ragdoll>();
        var parts = build.Holder.AddSlot(Ragdoll.PartsName);
        var scale = parts.GlobalScale;
        build.Scale = MathF.Max(1e-6f, MathF.Abs(scale.x));

        float shoulders = Length(At(BodyNode.LeftUpperArm), At(BodyNode.RightUpperArm));
        float hipWidth = across.Length;
        var neck = Bone(BodyNode.Neck) is { } neckBone ? build.Rest.Position(neckBone) : head - build.Up * (trunk * 0.15f);
        var chestBone = Bone(BodyNode.Chest) ?? Bone(BodyNode.UpperChest) ?? Bone(BodyNode.Spine);
        var chestAt = chestBone != null ? build.Rest.Position(chestBone) : hips;
        float H = build.Height;

        float hipsTop = chestBone != null ? MathF.Max(0.05f * H, float3.Dot(chestAt - hips, build.Up)) : float3.Dot(neck - hips, build.Up);
        var pelvis = Add(build, parts, "Hips", Bone(BodyNode.Hips)!, build.Up, hipsTop, chestBone != null ? 0.16f : 0.46f);
        float low = 0.045f * H;
        Box(build, pelvis, new float3(MathF.Max(hipWidth * 1.5f, shoulders * 0.65f), hipsTop + low, shoulders * 0.48f), new float3(0f, (hipsTop - low) * 0.5f, 0f));

        var torso = pelvis;
        if (chestBone != null)
        {
            float chestTall = MathF.Max(0.08f * H, float3.Dot(neck - chestAt, build.Up));
            torso = Add(build, parts, "Chest", chestBone, build.Up, chestTall, 0.30f);
            Box(build, torso, new float3(shoulders * 0.85f, chestTall * 0.96f, shoulders * 0.5f), new float3(0f, chestTall * 0.5f, 0f));
            Ball(build, torso, pelvis, float3.Zero, build.Up, 35f, 30f);
        }

        float headSize = 0.062f * H;
        var skull = Add(build, parts, "Head", Bone(BodyNode.Head)!, build.Up, headSize * 2f, 0.08f);
        var ball = skull.Slot.AttachComponent<SphereCollider>();
        ball.Radius.Value = headSize / build.Scale;
        ball.Offset.Value = new float3(0f, headSize * 0.85f / build.Scale, 0f);
        Ball(build, skull, torso, skull.Slot.GlobalPointToLocal(neck), build.Up, 45f, 60f);

        foreach (bool left in new[] { true, false })
        {
            string side = left ? "Left " : "Right ";
            var outward = left ? -build.Right : build.Right;
            BodyNode Side(BodyNode leftNode) => left ? leftNode : Right(leftNode);

            var upperAt = At(Side(BodyNode.LeftUpperArm));
            var lowerAt = At(Side(BodyNode.LeftLowerArm));
            var handBone = Bone(Side(BodyNode.LeftHand));
            var handAt = handBone != null ? build.Rest.Position(handBone) : lowerAt + Safe(lowerAt - upperAt, outward) * (Length(upperAt, lowerAt) * 0.9f);
            var upper = Limb(build, parts, side + "Upper Arm", Bone(Side(BodyNode.LeftUpperArm))!, lowerAt - upperAt, 0.028f, 0.028f);
            Ball(build, upper, torso, float3.Zero, outward * 0.75f + build.Front * 0.45f - build.Up * 0.35f, 80f, 60f);
            var lower = Limb(build, parts, side + "Lower Arm", Bone(Side(BodyNode.LeftLowerArm))!, handAt - lowerAt, 0.023f, 0.017f);
            Fold(build, lower, upper, build.Front, 145f);
            if (handBone != null)
            {
                var hand = Limb(build, parts, side + "Hand", handBone, HandWay(build, rig, Side, handAt, lowerAt), 0.02f, 0.007f);
                Ball(build, hand, lower, float3.Zero, hand.Way, 60f, 20f);
            }

            var hipAt = At(Side(BodyNode.LeftUpperLeg));
            var kneeAt = At(Side(BodyNode.LeftLowerLeg));
            var footBone = Bone(Side(BodyNode.LeftFoot));
            var footAt = footBone != null ? build.Rest.Position(footBone) : kneeAt + Safe(kneeAt - hipAt, -build.Up) * (leg * 0.95f);
            var thigh = Limb(build, parts, side + "Upper Leg", Bone(Side(BodyNode.LeftUpperLeg))!, kneeAt - hipAt, 0.042f, 0.115f);
            Ball(build, thigh, pelvis, float3.Zero, build.Up * -0.8f + build.Front * 0.6f + outward * 0.15f, 65f, 35f);
            var calf = Limb(build, parts, side + "Lower Leg", Bone(Side(BodyNode.LeftLowerLeg))!, footAt - kneeAt, 0.03f, 0.045f);
            Fold(build, calf, thigh, -build.Front, 150f);
            if (footBone != null)
            {
                var toesBone = Bone(Side(BodyNode.LeftToes));
                var sole = toesBone != null ? build.Rest.Position(toesBone) - footAt : build.Front * (0.11f * H) - build.Up * (0.03f * H);
                float reach = System.Math.Clamp(sole.Length * 1.35f, 0.08f * H, 0.2f * H);
                var foot = Add(build, parts, side + "Foot", footBone, Safe(sole, build.Front), reach, 0.015f);
                Box(build, foot, new float3(0.05f * H, reach * 1.2f, 0.04f * H), new float3(0f, reach * 0.4f, 0f));
                Ball(build, foot, calf, float3.Zero, foot.Way, 35f, 15f);
            }
        }

        Finish(build, rig, pelvis, torso, skull, chestBone);
        return build.Doll;
    }

    private static void Finish(Build build, HumanoidRig rig, Part pelvis, Part torso, Part skull, Slot? chestBone)
    {
        var doll = build.Doll;
        float total = Guess(build.Height), sum = 0f;
        foreach (var part in build.Parts)
            sum += part.Share;
        foreach (var part in build.Parts)
            part.Body.Mass.Value = BodyMass.Round(total * part.Share / sum);

        doll.Model.Target = rig.Slot;
        doll.Front.Value = (rig.Slot.GlobalRotation.Inverse * build.Front).Normalized;
        foreach (var part in build.Parts)
        {
            doll.Parts.Add(part.Body);
            // spine bones between pelvis and torso, parents first
            if (ReferenceEquals(part, torso) && !ReferenceEquals(torso, pelvis))
            {
                foreach (var node in new[] { BodyNode.Spine, BodyNode.Chest })
                {
                    if (rig.TryGetBone(node) is { IsDestroyed: false } between && !ReferenceEquals(between, chestBone) && chestBone!.IsDescendantOf(between))
                        Carry(build, between, pelvis, torso, 0.5f);
                }
            }
            if (ReferenceEquals(part, skull) && rig.TryGetBone(BodyNode.Neck) is { IsDestroyed: false } neck && skull.Bone.IsDescendantOf(neck))
                Carry(build, neck, torso, skull, 0.5f);
            Carry(build, part.Bone, part, null, 0f);
        }
        doll.Weight.Value = BodyMass.Round(total);
        doll.Attach(pelvis.Slot.Parent!);
    }

    private static void Carry(Build build, Slot bone, Part from, Part? to, float share)
    {
        var entry = build.Doll.Bones.Add();
        var turn = build.Rest.Rotation(bone);
        entry.Bone.Target = bone;
        entry.From.Target = from.Slot;
        entry.Turn.Value = (from.Slot.GlobalRotation.Inverse * turn).Normalized;
        if (to != null)
        {
            entry.To.Target = to.Slot;
            entry.TurnTo.Value = (to.Slot.GlobalRotation.Inverse * turn).Normalized;
            entry.Share.Value = share;
        }
        entry.Moves.Value = to == null && ReferenceEquals(from, build.Parts[0]);
        entry.StandPosition.Value = bone.LocalPosition.Value;
        entry.StandRotation.Value = bone.LocalRotation.Value;
    }

    // metres in, kg out. 1.72 m is about 70 kg and everything else scales from there
    private static float Guess(float height)
    {
        float size = height / 1.72f;
        return System.Math.Clamp(70f * size * size * size, 0.5f, 20000f);
    }

    private static Part Add(Build build, Slot parent, string name, Slot bone, float3 way, float length, float share)
    {
        var part = new Part { Name = name, Bone = bone, Way = way.Normalized, Length = length, Share = share };
        var slot = part.Slot = parent.AddSlot(name);
        slot.GlobalPosition = build.Rest.Position(bone);
        slot.GlobalRotation = Facing(part.Way, build.Front, build.Up);
        part.Body = slot.AttachComponent<RigidBody>();
        part.Body.AngularDamping.Value = 1.5f;
        part.Body.LinearDamping.Value = 0.1f;
        var grab = slot.AttachComponent<Grabbable>();
        grab.Scalable.Value = false;
        grab.BlockWhenWorn.Value = true;
        // UsePhysics so a grabbed hand or foot drags the rest of the body along
        grab.WhenGrabbed.Value = Interaction.GrabMotion.UsePhysics;
        build.Parts.Add(part);
        return part;
    }

    private static Part Limb(Build build, Slot parent, string name, Slot bone, float3 along, float thick, float share)
    {
        float length = MathF.Max(along.Length, 0.02f * build.Height);
        var part = Add(build, parent, name, bone, Safe(along, -build.Up), length, share);
        var capsule = part.Slot.AttachComponent<CapsuleCollider>();
        float radius = MathF.Min(thick * build.Height, length * 0.45f);
        capsule.Radius.Value = radius / build.Scale;
        capsule.Height.Value = length / build.Scale;
        capsule.Offset.Value = new float3(0f, length * 0.5f / build.Scale, 0f);
        return part;
    }

    private static void Box(Build build, Part part, float3 size, float3 middle)
    {
        var box = part.Slot.AttachComponent<BoxCollider>();
        box.Size.Value = size / build.Scale;
        box.Offset.Value = middle / build.Scale;
    }

    // middle is the direction the bone points at the centre of the joints range
    private static void Ball(Build build, Part part, Part onto, float3 anchor, float3 middle, float swing, float twist)
    {
        var joint = part.Slot.AttachComponent<BallJoint>();
        joint.Anchor.Value = anchor;
        joint.Axis.Value = float3.Up;
        joint.ConnectedBody.Target = onto.Body;
        joint.SwingLimit.Value = swing;
        joint.TwistLimit.Value = twist;
        joint.JointPose(out _, out var turn);
        var home = PhysicsJoint.Arc(part.Way, middle.Normalized) * turn;
        joint.ConnectedRotation.Value = (onto.Slot.GlobalRotation.Inverse * home).Normalized;
    }

    // hinge that folds part towards toward, from 3 degrees past straight up to most degrees. a rest pose thats already bent
    // counts towards that
    private static void Fold(Build build, Part part, Part onto, float3 toward, float most)
    {
        var way = onto.Way;
        var side = toward - way * float3.Dot(toward, way);
        side = side.LengthSquared > 1e-4f ? side.Normalized : Safe(float3.Cross(way, build.Right), build.Up);
        var axis = float3.Cross(way, side).Normalized;
        float bent = MathF.Atan2(float3.Dot(part.Way, side), float3.Dot(part.Way, way)) * Degrees;
        if (!float.IsFinite(bent) || MathF.Abs(bent) > 100f)
            bent = 0f;
        var joint = part.Slot.AttachComponent<HingeJoint>();
        joint.Axis.Value = (part.Slot.GlobalRotation.Inverse * axis).Normalized;
        joint.ConnectedBody.Target = onto.Body;
        joint.LowerAngle.Value = -MathF.Max(0f, bent) - 3f;
        joint.UpperAngle.Value = most - bent;
        joint.UseLimits.Value = true;
    }

    private static float3 HandWay(Build build, HumanoidRig rig, Func<BodyNode, BodyNode> side, float3 hand, float3 elbow)
    {
        var along = Safe(hand - elbow, build.Right);
        foreach (var node in new[] { BodyNode.LeftMiddleFinger_Proximal, BodyNode.LeftIndexFinger_Proximal, BodyNode.LeftRingFinger_Proximal })
        {
            if (rig.TryGetBone(side(node)) is { IsDestroyed: false } knuckle && build.Rest.Position(knuckle) - hand is var palm && palm.Length > 0.01f * build.Height)
                return palm * 1.9f;
        }
        return along * (0.1f * build.Height);
    }

    private static float Shin(Build build, Slot knee, Slot? foot, float leg)
        => foot != null ? Length(build.Rest.Position(knee), build.Rest.Position(foot)) : leg * 0.95f;

    private static float3 Toes(RagdollRest rest, Slot? foot, Slot? toes)
        => foot != null && toes != null ? rest.Position(toes) - rest.Position(foot) : float3.Zero;

    private static float Length(in float3 a, in float3 b) => float3.Distance(a, b);

    private static float3 Safe(float3 way, float3 otherwise) => way.LengthSquared > 1e-10f ? way.Normalized : otherwise;

    // up along way, forward as near to front as that allows
    private static floatQ Facing(float3 way, float3 front, float3 spare)
    {
        var turn = PhysicsJoint.Arc(float3.Up, way);
        var now = turn * float3.Forward;
        var want = front - way * float3.Dot(front, way);
        if (want.LengthSquared < 0.05f)
            want = spare - way * float3.Dot(spare, way);
        if (want.LengthSquared < 1e-6f)
            return turn;
        want = want.Normalized;
        float angle = MathF.Atan2(float3.Dot(float3.Cross(now, want), way), float3.Dot(now, want));
        return (floatQ.AxisAngleRad(way, angle) * turn).Normalized;
    }

    private static BodyNode Right(BodyNode left) => left switch
    {
        BodyNode.LeftUpperArm => BodyNode.RightUpperArm,
        BodyNode.LeftLowerArm => BodyNode.RightLowerArm,
        BodyNode.LeftHand => BodyNode.RightHand,
        BodyNode.LeftUpperLeg => BodyNode.RightUpperLeg,
        BodyNode.LeftLowerLeg => BodyNode.RightLowerLeg,
        BodyNode.LeftFoot => BodyNode.RightFoot,
        BodyNode.LeftToes => BodyNode.RightToes,
        BodyNode.LeftMiddleFinger_Proximal => BodyNode.RightMiddleFinger_Proximal,
        BodyNode.LeftIndexFinger_Proximal => BodyNode.RightIndexFinger_Proximal,
        BodyNode.LeftRingFinger_Proximal => BodyNode.RightRingFinger_Proximal,
        _ => left,
    };
}
