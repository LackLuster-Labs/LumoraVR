// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// plain math, no world access. Place = middle knuckle and hand axes in item space, fingers are parent relative
// joint rotations in HandPoseHelper order
internal static class GrabPoseMath
{
    public const int AllFingers = 0b11111;
    public const float ToRadians = MathF.PI / 180f;
    public const float ToDegrees = 180f / MathF.PI;

    public readonly struct Place
    {
        public readonly float3 Position;
        public readonly floatQ Rotation;

        public Place(float3 position, floatQ rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        public static Place Lerp(in Place from, in Place to, float t)
            => new(from.Position + (to.Position - from.Position) * t, floatQ.Slerp(from.Rotation, to.Rotation, t).Normalized);
    }

    // the slide runs along Axis, the turn goes round TurnAxis through Centre. either can be on without the other - xlinka
    public readonly struct Rail
    {
        public readonly bool Slides;
        public readonly float3 Axis, Centre, TurnAxis;
        public readonly float Min, Max, TurnMin, TurnMax;

        public Rail(GrabPose pose, Chirality side)
        {
            Axis = pose.SlideAxis.Value;
            Centre = pose.SlideCentre.Value;
            TurnAxis = pose.TurnAxis.Value;
            Min = MathF.Min(pose.SlideMin.Value, pose.SlideMax.Value);
            Max = MathF.Max(pose.SlideMin.Value, pose.SlideMax.Value);
            TurnMin = MathF.Min(pose.TurnMin.Value, pose.TurnMax.Value);
            TurnMax = MathF.Max(pose.TurnMin.Value, pose.TurnMax.Value);
            float length = Axis.Length;
            if (!Sane(TurnAxis) || TurnAxis.LengthSquared < 1e-10f)
                TurnAxis = Axis;
            float turnLength = TurnAxis.Length;
            Slides = pose.Slides && length > 1e-5f && turnLength > 1e-5f && Sane(Axis) && Sane(Centre)
                && float.IsFinite(Min) && float.IsFinite(Max) && float.IsFinite(TurnMin) && float.IsFinite(TurnMax);
            if (!Slides)
                return;
            Axis /= length;
            TurnAxis /= turnLength;
            if (side == pose.MadeFor)
                return;
            // a turn runs the other way in a mirror
            var mirror = pose.MirrorAcross.Value;
            Axis = Mirror(Axis, mirror);
            TurnAxis = Mirror(TurnAxis, mirror);
            Centre = Mirror(Centre, mirror);
            (TurnMin, TurnMax) = (-TurnMax, -TurnMin);
        }

        public bool FullTurn => TurnMax - TurnMin >= 359.9f;

        // x metres along, y degrees round
        public float2 Limit(float2 slide)
        {
            float turn = Wrap(slide.y);
            if (!FullTurn)
            {
                // with a range past 180 degrees an angle may need 360 added or taken off to land
                // inside it, else clamp to the nearer end
                if (turn < TurnMin && turn + 360f <= TurnMax) turn += 360f;
                else if (turn > TurnMax && turn - 360f >= TurnMin) turn -= 360f;
                else if (turn < TurnMin || turn > TurnMax)
                    turn = MathF.Abs(Wrap(turn - TurnMin)) < MathF.Abs(Wrap(turn - TurnMax)) ? TurnMin : TurnMax;
            }
            return new float2(System.Math.Clamp(slide.x, Min, Max), turn);
        }

        public Place Move(in Place place, float2 slide)
        {
            if (!Slides)
                return place;
            var turn = floatQ.AxisAngle(TurnAxis, slide.y * ToRadians);
            return new Place(Centre + turn * (place.Position - Centre) + Axis * slide.x, (turn * place.Rotation).Normalized);
        }
    }

    public static bool Sane(float3 v)
        => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) && v.LengthSquared < 1e8f;

    // a zero turn off the wire would collapse the hand
    public static floatQ Unit(floatQ q)
    {
        float length = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        return length > 0.25f && float.IsFinite(length) ? q.Normalized : floatQ.Identity;
    }

    public static float Wrap(float degrees)
    {
        degrees %= 360f;
        return degrees > 180f ? degrees - 360f : degrees < -180f ? degrees + 360f : degrees;
    }

    public static float Angle(in floatQ a, in floatQ b)
        => 2f * MathF.Acos(System.Math.Clamp(MathF.Abs(floatQ.Dot(a, b)), 0f, 1f)) * ToDegrees;

    // signed turn of q about a unit axis, degrees
    public static float TwistAbout(in floatQ q, in float3 axis)
        => Wrap(2f * MathF.Atan2(q.x * axis.x + q.y * axis.y + q.z * axis.z, q.w) * ToDegrees);

    public static float3 Mirror(float3 v, GrabPoseMirror across) => across switch
    {
        GrabPoseMirror.UpDown => new float3(v.x, -v.y, v.z),
        GrabPoseMirror.FrontBack => new float3(v.x, v.y, -v.z),
        _ => new float3(-v.x, v.y, v.z),
    };

    // the two hands axes mirror across their own x, so the other mirror planes need an extra 180 degree turn
    public static floatQ Mirror(floatQ q, GrabPoseMirror across) => (across switch
    {
        GrabPoseMirror.UpDown => new floatQ(-q.x, q.y, -q.z, q.w) * new floatQ(0f, 0f, 1f, 0f),
        GrabPoseMirror.FrontBack => new floatQ(-q.x, -q.y, q.z, q.w) * new floatQ(0f, 1f, 0f, 0f),
        _ => new floatQ(q.x, -q.y, -q.z, q.w),
    }).Normalized;

    public static Place PlaceOf(GrabPose pose, Chirality side)
    {
        var position = pose.Position.Value;
        var rotation = Unit(pose.Rotation.Value);
        return side == pose.MadeFor ? new Place(position, rotation) : Flip(new Place(position, rotation), pose.MirrorAcross.Value);
    }

    public static Place Flip(in Place place, GrabPoseMirror across)
        => new(Mirror(place.Position, across), Mirror(place.Rotation, across));

    private static readonly floatQ[] OpenLeft = OpenHand(Chirality.Left);
    private static readonly floatQ[] OpenRight = OpenHand(Chirality.Right);

    private static floatQ[] OpenHand(Chirality side)
    {
        var positions = HandPoseHelper.NewPositions();
        var rotations = HandPoseHelper.NewRotations();
        HandPoseModel.BuildOpenPose(side, positions, rotations);
        HandPoseHelper.ToHierarchy(positions, rotations);
        return rotations;
    }

    public static floatQ[] Open(Chirality side) => side == Chirality.Left ? OpenLeft : OpenRight;

    // wrist to the middle knuckle of the model hand, in the hands axes
    public static float3 ModelKnuckle(Chirality side) => side == Chirality.Left ? KnuckleLeft : KnuckleRight;

    private static readonly float3 KnuckleLeft = Knuckle(Chirality.Left);
    private static readonly float3 KnuckleRight = Knuckle(Chirality.Right);

    private static float3 Knuckle(Chirality side)
    {
        var positions = HandPoseHelper.NewPositions();
        HandPoseModel.BuildOpenPose(side, positions, HandPoseHelper.NewRotations());
        return positions[HandPoseHelper.IndexOf(FingerType.Middle, FingerSegmentType.Proximal)];
    }

    // bend 0..2 to its joint, a thumb starts at Metacarpal and has no Intermediate
    public static FingerSegmentType Joint(FingerType finger, int bend)
        => FingerSegmentType.Metacarpal + (finger == FingerType.Thumb ? bend == 2 ? 3 : bend : bend + 1);

    private static float Fan(FingerType finger, Chirality side)
        => (side == Chirality.Left ? -1f : 1f) * (finger is FingerType.Ring or FingerType.Pinky ? -1f : 1f);

    public static void Write(GrabFinger finger, FingerType type, Chirality side, floatQ[] joints)
        => Write(finger.Bend.Value, finger.Spread.Value, finger.Twist.Value, type, side, joints);

    public static void Write(float3 bend, float spread, float twist, FingerType type, Chirality side, floatQ[] joints)
    {
        if (!Sane(bend)) bend = float3.Zero;
        if (!float.IsFinite(spread)) spread = 0f;
        if (!float.IsFinite(twist)) twist = 0f;
        var open = Open(side);
        if (type != FingerType.Thumb)
        {
            int palm = HandPoseHelper.IndexOf(type, FingerSegmentType.Metacarpal);
            joints[palm] = open[palm];
        }
        int first = HandPoseHelper.IndexOf(type, Joint(type, 0));
        int middle = HandPoseHelper.IndexOf(type, Joint(type, 1));
        int last = HandPoseHelper.IndexOf(type, Joint(type, 2));
        int tip = HandPoseHelper.IndexOf(type, FingerSegmentType.Tip);
        joints[first] = (open[first]
            * floatQ.AxisAngle(float3.Up, spread * Fan(type, side) * ToRadians)
            * floatQ.AxisAngle(float3.Right, bend.x * ToRadians)
            * floatQ.AxisAngle(float3.Forward, twist * (side == Chirality.Left ? -1f : 1f) * ToRadians)).Normalized;
        joints[middle] = (open[middle] * floatQ.AxisAngle(float3.Right, bend.y * ToRadians)).Normalized;
        joints[last] = (open[last] * floatQ.AxisAngle(float3.Right, bend.z * ToRadians)).Normalized;
        joints[tip] = open[tip];
    }

    // inverse of Write, a middle or tip joint only keeps its bend
    public static void Read(FingerType type, Chirality side, floatQ[] joints, out float3 bend, out float spread, out float twist)
    {
        var open = Open(side);
        int first = HandPoseHelper.IndexOf(type, Joint(type, 0));
        int middle = HandPoseHelper.IndexOf(type, Joint(type, 1));
        int last = HandPoseHelper.IndexOf(type, Joint(type, 2));
        var off = (open[first].Inverse * joints[first]).Normalized;
        var along = off * float3.Forward;
        // spread is undefined for a finger pointing straight down, use 0 there and leave the rest to the twist
        float flat = along.x * along.x + along.z * along.z;
        float side0 = 0f, bend0;
        if (flat > 1e-7f && along.z < 0f && along.y < 0f)
        {
            side0 = MathF.Atan2(-along.x, -along.z);
            bend0 = MathF.PI - MathF.Asin(System.Math.Clamp(-along.y, -1f, 1f));
        }
        else
        {
            if (flat > 1e-7f)
                side0 = MathF.Atan2(along.x, along.z);
            bend0 = MathF.Asin(System.Math.Clamp(-along.y, -1f, 1f));
        }
        var rest = floatQ.AxisAngle(float3.Right, -bend0) * floatQ.AxisAngle(float3.Up, -side0) * off;
        spread = Wrap(side0 * ToDegrees) * Fan(type, side);
        twist = TwistAbout(rest, float3.Forward) * (side == Chirality.Left ? -1f : 1f);
        bend = new float3(Wrap(bend0 * ToDegrees),
            TwistAbout((open[middle].Inverse * joints[middle]).Normalized, float3.Right),
            TwistAbout((open[last].Inverse * joints[last]).Normalized, float3.Right));
    }

    public static void CopyFinger(floatQ[] from, floatQ[] to, FingerType finger)
    {
        for (var segment = FingerSegmentType.Metacarpal; segment <= FingerSegmentType.Tip; segment++)
        {
            if (!finger.IsValidFinger(segment))
                continue;
            int index = HandPoseHelper.IndexOf(finger, segment);
            to[index] = from[index];
        }
    }

    public static void BlendFinger(floatQ[] from, floatQ[] to, FingerType finger, float t, floatQ[] into)
    {
        for (var segment = FingerSegmentType.Metacarpal; segment <= FingerSegmentType.Tip; segment++)
        {
            if (!finger.IsValidFinger(segment))
                continue;
            int index = HandPoseHelper.IndexOf(finger, segment);
            into[index] = floatQ.Slerp(from[index], to[index], t).Normalized;
        }
    }

    // a pose with the items GrabPoseGroups applied on top

    public sealed class Shape
    {
        public Place Place;
        public bool PlacesHand;
        public int Fingers;
        public readonly floatQ[] Joints = HandPoseHelper.NewRotations();

        private readonly floatQ[] _first = HandPoseHelper.NewRotations();
        private readonly floatQ[] _second = HandPoseHelper.NewRotations();

        public void Take(GrabPoses item, GrabPose pose, Chirality side, float trigger, float grip)
        {
            Place = PlaceOf(pose, side);
            PlacesHand = pose.PlacesHand.Value;
            Fingers = Lay(pose, side, Joints);
            if (!pose.UseGroups.Value)
                return;
            var groups = item.Groups;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i] is { IsDestroyed: false } group && group.Enabled.Value)
                    Blend(group, side, group.At(trigger, grip));
            }
        }

        // one group at a given blend on top of a hold, ignores the trigger and grip values on the item
        public void TakeStep(GrabPose? hold, GrabPoseGroup? group, float at, Chirality side)
        {
            Fingers = 0;
            PlacesHand = false;
            Place = new Place(float3.Zero, floatQ.Identity);
            if (hold != null)
            {
                Place = PlaceOf(hold, side);
                PlacesHand = hold.PlacesHand.Value;
                Fingers = Lay(hold, side, Joints);
            }
            if (group != null)
                Blend(group, side, at);
        }

        private static int Lay(GrabPose pose, Chirality side, floatQ[] joints)
        {
            int posed = 0;
            foreach (var type in HandPoseHelper.Fingers)
            {
                var finger = pose.Finger(type);
                if (!finger.Posed.Value)
                    continue;
                posed |= 1 << (int)type;
                Write(finger, type, side, joints);
            }
            return posed;
        }

        private void Blend(GrabPoseGroup group, Chirality side, float at)
        {
            GrabPose? from = null, to = null;
            int fitting = 0;
            for (int i = 0; i < group.Steps.Count; i++)
                if (group.Steps[i]?.Fits(side) == true)
                    fitting++;
            if (fitting == 0)
                return;
            at = float.IsFinite(at) ? System.Math.Clamp(at, 0f, 1f) * (fitting - 1) : 0f;
            int first = System.Math.Min((int)at, System.Math.Max(fitting - 2, 0));
            float t = at - first;
            for (int i = 0, n = 0; i < group.Steps.Count; i++)
            {
                var step = group.Steps[i];
                if (step?.Fits(side) != true)
                    continue;
                if (n == first) from = step;
                else if (n == first + 1) to = step;
                n++;
            }
            if (from == null)
                return;
            to ??= from;

            int fromFingers = Lay(from, side, _first);
            int toFingers = ReferenceEquals(from, to) ? fromFingers : Lay(to, side, _second);
            var second = ReferenceEquals(from, to) ? _first : _second;
            foreach (var type in HandPoseHelper.Fingers)
            {
                int bit = 1 << (int)type;
                if (((fromFingers | toFingers) & bit) == 0)
                    continue;
                // a step that leaves a finger alone hands it back to the pose underneath
                bool under = (Fingers & bit) != 0;
                if ((fromFingers & bit) == 0)
                {
                    if (!under) { CopyFinger(second, Joints, type); Fingers |= bit; continue; }
                    BlendFinger(Joints, second, type, t, Joints);
                }
                else if ((toFingers & bit) == 0)
                {
                    if (!under) CopyFinger(_first, Joints, type);
                    else BlendFinger(_first, Joints, type, t, Joints);
                }
                else
                    BlendFinger(_first, second, type, t, Joints);
                Fingers |= bit;
            }

            bool fromPlaces = from.PlacesHand.Value, toPlaces = to.PlacesHand.Value;
            if (!fromPlaces && !toPlaces)
                return;
            var a = fromPlaces || !PlacesHand ? PlaceOf(fromPlaces ? from : to, side) : Place;
            var b = toPlaces || !PlacesHand ? PlaceOf(toPlaces ? to : from, side) : Place;
            Place = Place.Lerp(in a, in b, t);
            PlacesHand = true;
        }
    }

    // distance plus turn, 1 = 12 cm off or 60 degrees off
    public static float Cost(in Place hand, in Place pose, float3 scale, out float distance, out float angle)
    {
        distance = ((hand.Position - pose.Position) * scale).Length;
        angle = Angle(hand.Rotation, pose.Rotation);
        return distance / 0.12f + angle / 60f;
    }

    public static float2 BestSlide(in Rail rail, in Place place, in Place hand, float3 scale)
    {
        if (!rail.Slides)
            return float2.Zero;
        float along = float3.Dot(hand.Position - place.Position, rail.Axis);
        float byTurn = TwistAbout((hand.Rotation * place.Rotation.Inverse).Normalized, rail.TurnAxis);
        Span<float> turns = stackalloc float[4] { byTurn, byTurn, 0f, 0f };
        var from = place.Position - rail.Centre;
        from -= rail.TurnAxis * float3.Dot(from, rail.TurnAxis);
        var to = hand.Position - rail.Centre;
        to -= rail.TurnAxis * float3.Dot(to, rail.TurnAxis);
        if ((from * scale).LengthSquared > 1e-4f && (to * scale).LengthSquared > 1e-4f)
        {
            float byPlace = MathF.Atan2(float3.Dot(float3.Cross(from, to), rail.TurnAxis), float3.Dot(from, to)) * ToDegrees;
            turns[1] = byPlace;
            turns[2] = byTurn + Wrap(byPlace - byTurn) * 0.5f;
        }
        float2 best = default;
        float least = float.MaxValue;
        foreach (float turn in turns)
        {
            var slide = rail.Limit(new float2(along, turn));
            float cost = Cost(in hand, rail.Move(in place, slide), scale, out _, out _);
            if (cost < least)
            {
                least = cost;
                best = slide;
            }
        }
        return best;
    }
}
