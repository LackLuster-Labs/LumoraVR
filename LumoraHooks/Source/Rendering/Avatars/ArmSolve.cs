// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// Keep the shoulder position, segment lengths and bend side; clamp targets to reachable distances. - xlinka
// Global poses share one space; the hand takes the target rotation. - xlinka
internal static class ArmSolve
{
    private const float Tiny = 1e-6f;

    public static bool Solve(in Transform3D shoulder, in Transform3D elbow, in Transform3D wrist, in Transform3D target,
        out Transform3D newShoulder, out Transform3D newElbow, out Transform3D newHand)
    {
        newShoulder = shoulder;
        newElbow = elbow;
        newHand = target;
        var s = shoulder.Origin;
        var e = elbow.Origin;
        var w = wrist.Origin;
        float upper = (e - s).Length();
        float lower = (w - e).Length();
        if (upper < Tiny || lower < Tiny)
            return false;

        var toTarget = target.Origin - s;
        float reach = toTarget.Length();
        if (reach < Tiny)
            return false;
        var dir = toTarget / reach;
        float shortest = System.MathF.Abs(upper - lower) + 1e-4f;
        float longest = upper + lower - 1e-4f;
        reach = System.Math.Clamp(reach, shortest, System.MathF.Max(shortest, longest));

        // the bend keeps the side the arm bent to, a straight arm keeps the side its wrist leans off the line
        var bend = (e - s) - dir * (e - s).Dot(dir);
        if (bend.LengthSquared() < Tiny)
            bend = (w - s) - dir * (w - s).Dot(dir);
        if (bend.LengthSquared() < Tiny)
            bend = Perpendicular(dir);
        bend = bend.Normalized();

        float cos = System.Math.Clamp((upper * upper + reach * reach - lower * lower) / (2f * upper * reach), -1f, 1f);
        float sin = System.MathF.Sqrt(System.MathF.Max(0f, 1f - cos * cos));
        var newE = s + dir * (upper * cos) + bend * (upper * sin);
        var newW = s + dir * reach;

        var turnUpper = Arc((e - s) / upper, (newE - s).Normalized());
        newShoulder = new Transform3D(new Basis(turnUpper) * shoulder.Basis, s);
        var lowerAfter = new Basis(turnUpper) * (w - e);
        var turnLower = Arc(lowerAfter.Normalized(), (newW - newE).Normalized());
        newElbow = new Transform3D(new Basis(turnLower) * new Basis(turnUpper) * elbow.Basis, newE);
        newHand = new Transform3D(target.Basis, newW);
        return true;
    }

    // the shortest turn taking one unit direction onto another
    private static Quaternion Arc(in Vector3 from, in Vector3 to)
    {
        float dot = from.Dot(to);
        if (dot > 1f - 1e-6f)
            return Quaternion.Identity;
        if (dot < -1f + 1e-6f)
            return new Quaternion(Perpendicular(from), System.MathF.PI);
        var axis = from.Cross(to).Normalized();
        return new Quaternion(axis, System.MathF.Acos(System.Math.Clamp(dot, -1f, 1f)));
    }

    private static Vector3 Perpendicular(in Vector3 v)
    {
        var other = System.MathF.Abs(v.X) < 0.9f ? Vector3.Right : Vector3.Up;
        return v.Cross(other).Normalized();
    }
}
