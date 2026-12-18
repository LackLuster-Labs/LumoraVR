// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// where the simple menu stands in a headset. everything in the users own metres and radians, readable face +Z - xlinka
internal static class MenuPose
{
    private const float Degree = MathF.PI / 180f;

    // metres per canvas unit at 100 percent. text on the dash covers 1.25 thousandths of a radian a unit in its middle and
    // 1 in its corners. the small menu keeps over 1.25 out to 55 cm from the eyes, the big one over 1 in every corner
    public const float HandUnit = 0.0007f;
    public const float FrontUnit = 0.001f;
    // curvature of the big one. any more and its middle looks smaller than its sides and the rows sag
    public const float Bend = 0.2f;

    // leans back this much further than square to the eyes, like a book on a stand
    private const float ExtraLean = 4f * Degree;

    // an easy hold with the left hand, elbow at the side and wrist straight, the panel gets its turn from this so it
    // looks at the eyes there. position from the eyes, then the turn of the hand
    private static readonly float3 HandFromEyes = new(-0.12f, -0.465f, -0.34f);
    private static readonly floatQ HandTurn = Turned(-15f * Degree, 18f * Degree);
    // middle of the bottom edge in the hands frame. that frame is the beams own pose, its origin already sits on the front of
    // the controller, so this is just clear of the thumb and knuckles as the eyes see them. it stays there at any size - xlinka
    private static readonly float3 Foot = new(0.078f, 0.035f, -0.045f);
    private const float HandDistance = 0.45f;

    private static floatQ Turned(float yaw, float pitch) => floatQ.AxisAngleRad(float3.Up, yaw) * floatQ.AxisAngleRad(float3.Right, pitch);

    // in the frame of the tracked hand. height = the panels, metres
    public static void OnHand(Chirality side, float height, out float3 position, out floatQ rotation)
    {
        var inverse = HandTurn.Inverse;
        var eyes = inverse * (float3.Zero - HandFromEyes);
        var level = inverse * float3.Up;
        // its middle moves with the turn and the turn with its middle, a few rounds settle it
        var up = level;
        rotation = floatQ.Identity;
        position = Foot;
        for (int i = 0; i < 6; i++)
        {
            position = Foot + up * (height * 0.5f);
            var face = (eyes - position).Normalized;
            var right = float3.Cross(level, face).Normalized;
            up = float3.Cross(face, right);
            rotation = Facing(right, up, face);
        }
        if (side != Chirality.Right)
            return;
        position = new float3(-position.x, position.y, position.z);
        rotation = new floatQ(rotation.x, -rotation.y, -rotation.z, rotation.w);
    }

    private static floatQ Facing(in float3 right, in float3 up, in float3 face)
    {
        float yaw = MathF.Atan2(face.x, face.z);
        float pitch = -MathF.Asin(System.Math.Clamp(face.y, -1f, 1f));
        var turn = Turned(yaw, pitch);
        var flat = turn.Inverse * right;
        return (turn * floatQ.AxisAngleRad(float3.Forward, MathF.Atan2(flat.y, flat.x))).Normalized;
    }

    // in the frame of the level view. distance along the floor and height are to the middle of the picture, depth = how far
    // a bent panels middle sits behind its edges, degrees = turned off to the side
    public static void InFront(float distance, float height, float degrees, float depth, out float3 position, out floatQ rotation)
    {
        float turn = degrees * Degree;
        float lean = MathF.Atan2(-height, distance) + ExtraLean;
        rotation = Turned(turn, -lean);
        var middle = new float3(-distance * MathF.Sin(turn), height, -distance * MathF.Cos(turn));
        position = middle + rotation * float3.Forward * depth;
    }

    // what a texture has to give a canvas unit so it is as sharp to the eye as the dash at its stock place
    public static float PixelsPerUnit(bool onHand, float unit, float distance, float dashPixels)
    {
        const float DashAngle = 1f / 720f / 1.11f;
        return dashPixels * (unit / (onHand ? HandDistance : MathF.Max(0.1f, distance))) / DashAngle;
    }
}
