// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Math/Interpolation/Bezier Path", Description = "Follows connected cubic Bezier curves from a list of endpoints and control points, returning a position and tangent.",
    Keywords = "lerp list, gradient, spline path, path, many points")]
public sealed class BezierPath : ReadNode
{
    public static float Run(ScriptList<float>? points, float position, out float tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], t, out tangent);
    }

    public static double Run(ScriptList<double>? points, float position, out double tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], (double)t, out tangent);
    }

    public static float2 Run(ScriptList<float2>? points, float position, out float2 tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], t, out tangent);
    }

    public static float3 Run(ScriptList<float3>? points, float position, out float3 tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], t, out tangent);
    }

    public static float4 Run(ScriptList<float4>? points, float position, out float4 tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], t, out tangent);
    }

    public static color Run(ScriptList<color>? points, float position, out color tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], t, out tangent);
    }

    public static colorHDR Run(ScriptList<colorHDR>? points, float position, out colorHDR tangent)
    {
        tangent = default;
        if (!Locate(points, position, out int k, out float t, out var only))
            return only;
        var p = points!.Items;
        return BezierCurve.Run(p[k], p[k + 1], p[k + 2], p[k + 3], t, out tangent);
    }

    // index of the curve's first point at position. false when there's no curve, only holds the single value there is
    private static bool Locate<T>(ScriptList<T>? points, float position, out int first, out float t, out T only)
    {
        first = 0;
        t = 0f;
        only = default!;
        int count = points?.Count ?? 0;
        if (count == 0)
            return false;
        int curves = (count - 1) / 3;
        if (curves == 0)
        {
            only = points!.Items[0];
            return false;
        }
        ListSpan.Locate(curves, position, out int curve, out t);
        first = curve * 3;
        return true;
    }
}
