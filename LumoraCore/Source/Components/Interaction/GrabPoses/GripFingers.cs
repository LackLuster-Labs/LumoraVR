// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// finger solver for the pose editor. closes fingers until they touch, or bends one
// until its tip is at a point - xlinka
internal sealed class GripFingers
{
    public const float ThumbThick = 0.0095f;
    public const float FingerThick = 0.0085f;
    public const float PinkyThick = 0.0072f;

    // degrees, fully closed per joint. LeanBack = how far a finger bends backwards
    private static readonly float3 FingerClosed = new(85f, 100f, 65f);
    private static readonly float3 ThumbClosed = new(45f, 55f, 70f);
    private const float LeanBack = -12f;

    private readonly Chirality _side;
    private readonly GrabPoseMath.Place _place;
    private readonly float _size;
    private readonly float3[] _open;
    private readonly float3[] _points = HandPoseHelper.NewPositions();
    private readonly floatQ[] _turns = HandPoseHelper.NewRotations();

    public GripFingers(Chirality side, in GrabPoseMath.Place world, float size)
    {
        _side = side;
        _place = world;
        _size = size;
        _open = HandPoseHelper.NewPositions();
        var turns = HandPoseHelper.NewRotations();
        HandPoseModel.BuildOpenPose(side, _open, turns);
        HandPoseHelper.ToHierarchy(_open, turns);
    }

    public static float Thick(FingerType finger) => finger switch
    {
        FingerType.Thumb => ThumbThick,
        FingerType.Pinky => PinkyThick,
        _ => FingerThick,
    };

    public void Place(floatQ[] joints, float3[] world)
    {
        Array.Copy(_open, _points, _open.Length);
        Array.Copy(joints, _turns, _turns.Length);
        HandPoseHelper.ToFlat(_points, _turns);
        var knuckle = GrabPoseMath.ModelKnuckle(_side);
        for (int i = 0; i < world.Length; i++)
            world[i] = _place.Position + _place.Rotation * ((_points[i] - knuckle) * _size);
    }

    public float3 Wrist => _place.Position - _place.Rotation * (GrabPoseMath.ModelKnuckle(_side) * _size);

    private readonly float3[] _chain = new float3[4];

    private void Chain(FingerType type, float3 bend, float spread, float twist)
    {
        GrabPoseMath.Write(bend, spread, twist, type, _side, _turns);
        var turn = floatQ.Identity;
        var at = float3.Zero;
        var knuckle = GrabPoseMath.ModelKnuckle(_side);
        int n = 0;
        for (var segment = FingerSegmentType.Metacarpal; segment <= FingerSegmentType.Tip; segment++)
        {
            if (!type.IsValidFinger(segment))
                continue;
            int index = HandPoseHelper.IndexOf(type, segment);
            at += turn * _open[index];
            turn = turn * _turns[index];
            if (type == FingerType.Thumb || segment != FingerSegmentType.Metacarpal)
                _chain[n++] = _place.Position + _place.Rotation * ((at - knuckle) * _size);
        }
    }

    private bool Touches(GripSurface surface, FingerType type, int bone, float slack)
        => surface.Distance(_chain[bone], _chain[bone + 1]) <= Thick(type) * _size + slack;

    // curls from open and stops each joint as soon as anything past it touches. false = nothing was there to close on
    public bool Close(GripSurface surface, FingerType type, float spread, float twist, out float3 bend)
    {
        bool thumb = type == FingerType.Thumb;
        var most = thumb ? ThumbClosed : FingerClosed;
        float lean = thumb ? -20f : LeanBack;
        Span<bool> held = stackalloc bool[3];
        Span<float> at = stackalloc float[3] { lean, 0f, 0f };
        const int steps = 120;
        bool touched = false;
        // the base of a finger can already touch while open, ignore those hits or it would never curl
        Chain(type, new float3(at[0], at[1], at[2]), spread, twist);
        Span<bool> before = stackalloc bool[3];
        for (int bone = 0; bone < 3; bone++)
            before[bone] = Touches(surface, type, bone, 0f);

        for (int step = 1; step <= steps && !(held[0] && held[1] && held[2]); step++)
        {
            for (int joint = 0; joint < 3; joint++)
            {
                if (held[joint])
                    continue;
                float was = at[joint];
                float next = (joint == 0 ? lean : 0f) + (most[joint] - (joint == 0 ? lean : 0f)) * step / steps;
                at[joint] = next;
                Chain(type, new float3(at[0], at[1], at[2]), spread, twist);
                int bone = Hit(surface, type, joint, before);
                if (bone < 0)
                    continue;
                // bisect back to the last bend that doesnt touch
                float clear = was;
                for (int i = 0; i < 5; i++)
                {
                    at[joint] = (clear + next) * 0.5f;
                    Chain(type, new float3(at[0], at[1], at[2]), spread, twist);
                    if (Hit(surface, type, joint, before) >= 0) next = at[joint];
                    else clear = at[joint];
                }
                at[joint] = clear;
                touched = true;
                for (int j = 0; j <= bone; j++)
                    held[j] = true;
            }
        }
        // joints past the contact that hit nothing relax, else the finger ends clenched in the
        // air. a tip that nearly touched stays
        if (touched && !held[2])
        {
            Chain(type, new float3(at[0], at[1], at[2]), spread, twist);
            if (surface.Distance(_chain[2], _chain[3]) > (Thick(type) + 0.004f) * _size)
            {
                if (!held[1])
                    at[1] = MathF.Min(at[1], thumb ? 20f : 40f);
                at[2] = MathF.Min(at[2], at[1] * 0.6f + 4f);
            }
        }
        bend = new float3(at[0], at[1], at[2]);
        return touched;
    }

    // furthest bone from this joint on that touches now and didnt on the open hand, -1 for none
    private int Hit(GripSurface surface, FingerType type, int joint, Span<bool> before)
    {
        for (int bone = 2; bone >= joint; bone--)
        {
            if (before[bone] && bone < 2)
                continue;
            if (Touches(surface, type, bone, 0f))
                return bone;
        }
        return -1;
    }

    // tries thumb spreads round the palm and takes the one whose tip touches, closest to the current spread
    public bool CloseThumb(GripSurface surface, float spread, float twist, out float3 bend, out float found)
    {
        found = spread;
        float3 least = default;
        bool any = false;
        float best = float.MaxValue;
        foreach (float off in ThumbTries)
        {
            float tried = spread + off;
            if (tried is < -10f or > 75f)
                continue;
            if (!Close(surface, FingerType.Thumb, tried, twist, out var closed))
                continue;
            Chain(FingerType.Thumb, closed, tried, twist);
            // only the tip touching makes a grip, a thumb stuck inside the item doesnt
            float tip = surface.Distance(_chain[2], _chain[3]) / _size - ThumbThick;
            float depth = MathF.Min(tip, surface.Distance(_chain[1], _chain[2]) / _size - ThumbThick);
            float cost = MathF.Max(tip, 0f) * 4000f + MathF.Max(-depth - 0.0005f, 0f) * 40000f + MathF.Abs(off);
            if (cost >= best)
                continue;
            best = cost;
            least = closed;
            found = tried;
            any = true;
        }
        bend = any ? least : ThumbOpen;
        return any;
    }

    private static readonly float[] ThumbTries = { 0f, 12f, -12f, 24f, -24f, 36f, -36f, 50f, -50f };
    private static readonly float3 ThumbOpen = new(5f, 20f, 15f);

    // bend and spread that bring the tip as close to a world point as the finger allows,
    // the tip joint follows the middle one
    public void Reach(FingerType type, float3 target, float now, out float3 bend, out float spread)
    {
        bool thumb = type == FingerType.Thumb;
        var knuckle = GrabPoseMath.ModelKnuckle(_side);
        int first = HandPoseHelper.IndexOf(type, GrabPoseMath.Joint(type, 0));
        var open = GrabPoseMath.Open(_side);
        var start = _open[first];
        var frame = open[first];
        if (!thumb)
        {
            int palm = HandPoseHelper.IndexOf(type, FingerSegmentType.Metacarpal);
            start = _open[palm] + open[palm] * _open[first];
            frame = open[palm] * open[first];
        }
        var local = _place.Rotation.Inverse * (target - _place.Position) / _size + knuckle;
        var goal = frame.Inverse * (local - start);

        float a = _open[HandPoseHelper.IndexOf(type, GrabPoseMath.Joint(type, 1))].Length;
        float b = _open[HandPoseHelper.IndexOf(type, GrabPoseMath.Joint(type, 2))].Length;
        float c = _open[HandPoseHelper.IndexOf(type, FingerSegmentType.Tip)].Length;
        float follow = thumb ? 0.8f : 0.65f;
        float most = thumb ? 60f : 105f;

        float fan = _side == Chirality.Left ? -1f : 1f;
        if (type is FingerType.Ring or FingerType.Pinky)
            fan = -fan;
        // straight below the knuckle any spread fits, keep the current one there
        float out0 = MathF.Sqrt(goal.x * goal.x + goal.z * goal.z);
        float turned = (goal.z >= 0f ? MathF.Atan2(goal.x, goal.z) : MathF.Atan2(-goal.x, -goal.z)) * GrabPoseMath.ToDegrees * fan;
        float sure = System.Math.Clamp((out0 - 0.004f) / 0.014f, 0f, 1f);
        spread = System.Math.Clamp(now + (turned - now) * sure, thumb ? -25f : -18f, thumb ? 75f : 18f);
        var flat = floatQ.AxisAngle(float3.Up, -spread * fan * GrabPoseMath.ToRadians) * goal;

        float wanted = MathF.Sqrt(flat.y * flat.y + flat.z * flat.z);
        float low = 0f, high = most;
        for (int i = 0; i < 24; i++)
        {
            float middle = (low + high) * 0.5f;
            if (Span(a, b, c, middle, follow, out _) > wanted) low = middle;
            else high = middle;
        }
        float curl = (low + high) * 0.5f;
        Span(a, b, c, curl, follow, out float lead);
        float toward = MathF.Atan2(-flat.y, flat.z) * GrabPoseMath.ToDegrees;
        if (toward < -120f)
            toward += 360f;
        float root = System.Math.Clamp(toward - lead, thumb ? -25f : -25f, thumb ? 60f : 95f);
        bend = new float3(root, curl, curl * follow);
    }

    // knuckle to tip length for this middle bend. lead = how far that line points below the first bone
    private static float Span(float a, float b, float c, float curl, float follow, out float lead)
    {
        float m = curl * GrabPoseMath.ToRadians, t = m * (1f + follow);
        float z = a + b * MathF.Cos(m) + c * MathF.Cos(t);
        float y = b * MathF.Sin(m) + c * MathF.Sin(t);
        lead = MathF.Atan2(y, z) * GrabPoseMath.ToDegrees;
        return MathF.Sqrt(y * y + z * z);
    }
}
