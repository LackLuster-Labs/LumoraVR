// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

// world space, one hands pull for the next step
public struct GripAim
{
    // Point and Turn are now, Target and Wanted are where they should be at the end of the step
    public float3 Point;
    public float3 Target;
    public floatQ Turn;
    public floatQ Wanted;

    // the hands own motion, Ride is how much of Speed comes from whatever its user is riding in
    public float3 Speed;
    public float3 Spin;
    public float3 Ride;

    // newtons, the most it gives
    public float Strength;
}

public struct GripLoad
{
    // metres a second squared it falls with
    public float3 Fall;

    // share of its speed and spin the engines damping leaves it each step
    public float Keeps;
    public float KeepsSpin;
}

// HELD BY ITS PHYSICS, loose things only, anything on a joint goes through GripTies
// a damped spring per hand, solved for where the step ends so any weight at any step rate stays calm, and never
// stronger than the hand. several hands share the body evenly, no engine calls in here - xlinka
public static class GripSolve
{
    // swings a second and the damping ratio, 1 settles with no swing through
    public const float Frequency = 12f;
    public const float Ratio = 1f;

    // newton metres of wrist torque per newton of strength, far less when another hand holds it too
    private const float Wrist = 0.25f;
    private const float WristShared = 0.025f;

    // metres a second, caps the catch up so a stuck thing that comes free isnt fired at anyone
    private const float CatchUp = 6f;

    // share of the hands strength it counts on for stopping at the target
    internal const float Brake = 0.7f;

    // metres a second squared, how hard a hand is expected to brake. a body too heavy to stop that fast trails behind it
    internal const float HandStops = 15f;
    private const float WristStops = 100f;

    private const float Tau = MathF.PI * 2f;

    // impulse at the centre of mass and spin impulse about it, for right before the step
    public static void Step(in RigidBodyMotion motion, in GripLoad load, ReadOnlySpan<GripAim> hands, float step, out float3 impulse, out float3 turn)
    {
        impulse = float3.Zero;
        turn = float3.Zero;
        if (hands.Length == 0 || !(motion.InverseMass > 0f) || !(step > 0f))
            return;
        float share = 1f / hands.Length;
        for (int i = 0; i < hands.Length; i++)
        {
            One(motion, load, hands[i], share, step, out var push, out var twist);
            if (!Finite(push) || !Finite(twist))
                continue;
            impulse += push;
            turn += twist;
        }
    }

    private static void One(in RigidBodyMotion motion, in GripLoad load, in GripAim hand, float share, float step, out float3 push, out float3 twist)
    {
        float mass = share / motion.InverseMass;
        float strength = float.IsFinite(hand.Strength) ? MathF.Max(0f, hand.Strength) : 0f;
        float most = strength * step;
        float keeps = System.Math.Clamp(load.Keeps, 0.05f, 1f);
        float keepsSpin = System.Math.Clamp(load.KeepsSpin, 0.05f, 1f);

        // holding it up comes first. what's too heavy to lift still leaves some strength to drag it with
        var lift = load.Fall * (-mass * step / keeps);
        float lifts = lift.Length;
        if (lifts > most * 0.75f)
            lift *= most * 0.75f / lifts;

        float omega = Tau * Frequency;
        float pull = omega * omega;
        float soften = 1f / (1f + 2f * Ratio * omega * step + pull * step * step);

        var arm = hand.Point - motion.CenterOfMass;
        var speed = motion.VelocityAt(hand.Point);
        var gap = hand.Point - hand.Target + hand.Speed * step;
        var closing = (speed - hand.Speed - gap * (pull * step)) * soften;
        // only the hands own motion can stop dead, Ride is the vehicle the user sits in and that cant
        var byItself = hand.Speed - hand.Ride;
        var goes = Cut(closing, CatchUp) + byItself;
        float fast = goes.Length;
        if (fast > 1e-6f)
            goes = Cut(goes, Fastest(gap.Length, byItself.LengthSquared, Brake * Left(goes / -fast, lift, most) / (step * mass), HandStops));
        var change = (goes + hand.Ride) * (1f / keeps) - speed;

        var left = Between(hand.Turn, hand.Wanted);
        float wrist = most * (share < 1f ? WristShared : Wrist);
        var behind = hand.Spin * step - left;
        var turning = (motion.AngularVelocity - hand.Spin - behind * (pull * step)) * soften;
        var turns = turning + hand.Spin;
        float quick = turns.LengthSquared;
        if (quick > 1e-12f)
        {
            float give = float3.Dot(turns, motion.ApplyInverseInertia(turns)) / (quick * share);
            turns = Cut(turns, Fastest(behind.Length, hand.Spin.LengthSquared, Brake * wrist / step * give, WristStops));
        }
        var spin = turns * (1f / keepsSpin) - motion.AngularVelocity;

        // solved together, the push at the held spot turns the body too and the wrist only makes up the rest
        push = Within((change - float3.Cross(spin, arm)) * mass, lift, most);
        var whole = motion.ApplyInertia(spin) * share;
        var byHand = whole - float3.Cross(arm, push);
        if (byHand.LengthSquared > wrist * wrist)
        {
            // past the wrists limit the held spot still follows the hand and the body swings freely round it
            byHand = byHand.Normalized * wrist;
            var after = change - float3.Cross(motion.ApplyInverseInertia(byHand) * (1f / share), arm);
            push = Within(AtSpot(motion, arm, after, share), lift, most);
        }
        twist = float3.Cross(arm, push) + byHand;
        push += lift;
    }

    // impulse needed at arm to change the speed there by change
    private static float3 AtSpot(in RigidBodyMotion motion, in float3 arm, in float3 change, float share)
    {
        var x = Gives(motion, arm, float3.Right);
        var y = Gives(motion, arm, float3.Up);
        var z = Gives(motion, arm, float3.Forward);
        var yz = float3.Cross(y, z);
        float det = float3.Dot(x, yz);
        if (!(MathF.Abs(det) > 1e-24f) || !float.IsFinite(det))
            return change * (share / motion.InverseMass);
        return new float3(float3.Dot(yz, change), float3.Dot(float3.Cross(z, x), change), float3.Dot(float3.Cross(x, y), change)) * (share / det);
    }

    private static float3 Gives(in RigidBodyMotion motion, in float3 arm, in float3 along)
        => along * motion.InverseMass + float3.Cross(motion.ApplyInverseInertia(float3.Cross(arm, along)), arm);

    // strength left along way after what lift already uses
    private static float Left(in float3 way, in float3 lift, float most)
    {
        float along = float3.Dot(way, lift);
        return MathF.Max(0f, MathF.Sqrt(MathF.Max(0f, along * along + most * most - lift.LengthSquared)) - along);
    }

    private static float3 Within(in float3 push, in float3 lift, float most)
    {
        float length = push.Length;
        return length > 1e-12f ? Cut(push, Left(push / length, lift, most)) : push;
    }

    // fastest it can go and still stop within distance, while the hand itself brakes at handStops
    internal static float Fastest(float distance, float handSquared, float braking, float handStops)
        => MathF.Sqrt(MathF.Max(0f, braking) * (2f * distance + handSquared / handStops));

    private static float3 Cut(in float3 value, float most)
    {
        float length = value.Length;
        return length > most && length > 0f ? value * (most / length) : value;
    }

    // axis times radians from one to the other
    public static float3 Between(in floatQ from, in floatQ to)
    {
        var turn = (to * from.Inverse).Normalized;
        if (turn.w < 0f)
            turn = new floatQ(-turn.x, -turn.y, -turn.z, -turn.w);
        var axis = new float3(turn.x, turn.y, turn.z);
        float sine = axis.Length;
        return sine > 1e-7f ? axis * (2f * MathF.Atan2(sine, turn.w) / sine) : axis * 2f;
    }

    private static bool Finite(in float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
