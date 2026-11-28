// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void MathShapes()
    {
        foreach (var dims in new[] { "1D", "2D", "3D", "4D" })
        {
            string type = dims switch { "1D" => "float", "2D" => "float2", "3D" => "float3", _ => "float4" };
            // own noise table, so a position gives a different value than in the package. same kind of noise
            On("SimplexNoise_" + dims, s => One(s, "SimplexNoise", type, "noise", ("Position", "position", Zero)));
        }
        foreach (var lanes in new[] { "2", "3", "4" })
        {
            string type = "float" + lanes;
            On("RandomFloat" + lanes, s => One(s, "RandomFloat", $"{type},{type}", "result", ("Min", "min", Zero), ("Max", "max", Fill(type, 1d))));
            On("RandomLerpFloat" + lanes, s => One(s, "RandomLerp", $"{type},{type}", "result", ("Min", "a", Zero), ("Max", "b", Fill(type, 1d))));
        }
        foreach (var cls in new[] { "RandomLerpColor", "RandomLerpColorX" })
            On(cls, s => One(s, "RandomLerp", "colorHDR,colorHDR", "color", ("Min", "a", Zero), ("Max", "b", Zero)));
        // each channel its own draw with alpha held at 1, all four drawn, one draw for a grey, a hue at full colour -xlinka
        Family("RandomRGB", "Color ColorX", (s, _) => One(s, "RandomFloat", "color,color", "result"));
        Family("RandomRGBA", "Color ColorX", (s, _) =>
        {
            string pick = s.Add("RandomFloat", "color,color");
            s.Set(pick, "min", new[] { 0d, 0d, 0d, 0d });
            s.Out("", pick, "result");
        });
        Family("RandomGrayscale", "Color ColorX", (s, _) => One(s, "RandomLerp", "color,color", "color"));
        Family("RandomHue", "Color ColorX", (s, _) =>
        {
            string hue = s.Add("RandomFloat", "float,float");
            string color = s.Add("FromHsv");
            s.Wire(hue, "result", color, "hue");
            s.Out("", color, "color");
        });
        foreach (var (cls, ours, edge, inputs) in new[]
        {
            ("RandomPointInCircle", "RandomPointInCircle", "", false), ("RandomPointOnCircle", "RandomPointInCircle", "edge", false),
            ("RandomPointInSquare", "RandomPointInSquare", "", false), ("RandomPointOnSquare", "RandomPointInSquare", "edge", false),
            ("RandomPointInCube", "RandomPointInCube", "", false), ("RandomPointOnCube", "RandomPointInCube", "surface", false),
            ("RandomPointInSphere", "RandomPointInSphere", "", false), ("RandomPointOnSphere", "RandomPointInSphere", "surface", false),
            ("RandomPointInCone", "RandomPointInCone", "", true), ("RandomPointOnCone", "RandomPointInCone", "surface", true),
        })
        {
            string node = ours, flag = edge;
            bool sized = inputs;
            On(cls, s =>
            {
                string point = s.Add(node);
                if (flag.Length > 0)
                    s.Set(point, flag, true);
                if (sized)
                {
                    s.In("Height", point, "height", 1d);
                    s.In("BaseRadius", point, "radius", 0.5d);
                }
                s.Out("", point, "point");
            });
        }
        On("RandomRotation", s => One(s, "RandomRotation", null, "rotation"));
        On("RandomSlerpFloatQ", s => One(s, "RandomLerp", "floatQ,floatQ", "rotation",
            ("Min", "a", new[] { 0d, 0d, 0d, 1d }), ("Max", "b", new[] { 0d, 0d, 0d, 1d })));
        // no characters to draw from gives no text, where ours would draw letters and digits
        On("RandomString", s =>
        {
            string text = s.Add("RandomText");
            s.In("Length", text, "length", Zero);
            s.In("Characters", text, "characters", "");
            string count = s.Add("TextLength");
            s.In("Characters", count, "text", "");
            string none = s.Add("IsEqual", "int,int");
            s.Wire(count, "result", none, "a");
            s.Set(none, "b", 0d);
            string pick = s.Add("Conditional", "string");
            s.Wire(none, "result", pick, "condition");
            s.Set(pick, "whenTrue", "");
            s.Wire(text, "text", pick, "whenFalse");
            s.Out("", pick, "result");
        });
        On("RandomEnum", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            One(s, "RandomEnum", type, "result");
        });

        // ours starts at +x turning to +y, the package at +y turning to +x
        On("PointOnCircle", s =>
        {
            string turn = s.Add("Subtract", "float,float");
            s.Set(turn, "a", 0.25d);
            s.In("NormalizedPosition", turn, "b", Zero);
            string point = s.Add("PointOnCircle");
            s.Wire(turn, "result", point, "turn");
            s.In("Radius", point, "radius", 0.5d);
            s.Out("", point, "point");
        });
        // with two crossings the package puts the far one first
        On("LineCircleIntersections", s =>
        {
            string node = s.Add("LineCircleIntersections");
            s.In("Center", node, "center", Zero);
            s.In("Radius", node, "radius", Zero);
            s.In("LinePoint0", node, "a", Zero);
            s.In("LinePoint1", node, "b", Zero);
            s.Out("IntersectionCount", node, "count");
            s.Out("Intersection0", node, "second");
            s.Out("Intersection1", node, "first");
        });
        On("RayRectangleIntersection", s => Several(s, "RayRectIntersection", null,
            new[] { ("Origin", "origin"), ("Direction", "direction"), ("Rectangle", "rect") },
            ("Intersection", "point"), ("Intersects", "hit")));
        On("RayToLineIntersection", s => Several(s, "RaySegmentIntersection", null,
            new[] { ("Origin", "origin"), ("Direction", "direction"), ("LinePoint0", "a"), ("LinePoint1", "b") },
            ("Intersection", "point"), ("Intersects", "hit")));
        On("RayToLineIntersectionDistance", s => Several(s, "RaySegmentIntersection", null,
            new[] { ("Origin", "origin"), ("Direction", "direction"), ("LinePoint0", "a"), ("LinePoint1", "b") },
            ("Distance", "distance"), ("Intersects", "hit")));

        var cone = new[] { ("ConeCenter", "center"), ("ConeOrientation", "rotation"), ("ConeHeight", "height"), ("ConeBaseRadius", "radius"), ("Point", "point") };
        On("ClosestPointOnConeSurface", s => Several(s, "ClosestPointOnCone", null, cone, ("ClosestPoint", "closest"), ("IsPointInside", "inside")));
        On("DistanceFromCone", s => Several(s, "ClosestPointOnCone", null, cone, ("", "distance")));
        var sector = new[] { ("Center", "center"), ("Direction", "direction"), ("Radius", "radius"), ("Angle", "angle"), ("Point", "point") };
        On("ClosestPointOnSphericalSectorSurface", s => Several(s, "ClosestPointOnSector", null, sector,
            ("ClosestPoint", "closest"), ("IsPointInside", "inside")));
        On("DistanceFromSphericalSector", s => Several(s, "ClosestPointOnSector", null, sector, ("", "distance")));
        On("ClosestPointOnLine", s => Several(s, "ClosestPointOnSegment", "float3,float3,float3",
            new[] { ("LinePoint0", "a"), ("LinePoint1", "b"), ("Point", "point") }, ("", "closest")));
        On("ClosestPointsBetweenLines", s => Several(s, "ClosestPointsBetweenLines", null,
            new[] { ("LinePoint0", "pointA"), ("LineDir0", "directionA"), ("LinePoint1", "pointB"), ("LineDir1", "directionB") },
            ("Point0", "onA"), ("Point1", "onB")));
        On("RayPlaneIntersection", s => Several(s, "RayPlaneIntersection", null,
            new[] { ("RayOrigin", "origin"), ("RayDirection", "direction"), ("PlanePoint", "planePoint"), ("PlaneNormal", "planeNormal") },
            ("", "point")));
        On("RaySphereIntersection", s => Several(s, "RaySphereIntersection", null,
            new[] { ("Center", "center"), ("Radius", "radius"), ("RayOrigin", "origin"), ("RayDirection", "direction") },
            ("Point", "point"), ("IsIntersecting", "hit")));
        On("RotationAtTargetPoint", s => Several(s, "RotationAtTargetPoint", null,
            new[] { ("Pivot", "pivot"), ("Point", "point"), ("Direction", "direction"), ("TargetPoint", "target") }, ("", "rotation")));
        On("SphereForTangentLine", s => Several(s, "SphereForTangentLine", null,
            new[] { ("LinePoint", "linePoint"), ("LineDirection", "lineDirection"), ("SphereCenter", "center") },
            ("TangentPoint", "tangentPoint"), ("Radius", "radius")));
        On("TriangleNormal", s => Several(s, "TriangleNormal", null,
            new[] { ("Point0", "a"), ("Point1", "b"), ("Point2", "c") }, ("Normal", "normal"), ("IsValid", "valid")));
        // u starts a quarter turn apart, at the equator ours faces +x at 0 and the package +z, ffs
        foreach (var (cls, output) in new[] { ("PointOnUVSphere", "point"), ("OrientationOnUVSphere", "rotation") })
        {
            string port = output;
            On(cls, s =>
            {
                string uv = s.Add("Subtract", "float2,float2");
                s.In("UV", uv, "a", Zero);
                s.Set(uv, "b", new[] { 0.25d, 0d });
                string node = s.Add("PointOnUVSphere");
                s.Wire(uv, "result", node, "uv");
                s.In("Radius", node, "radius", 0.5d);
                s.Out("", node, port);
            });
        }

        On("RectFromXYWH", s => Several(s, "RectFromPositionSize", "float,float,float,float", new[] { ("X", "x"), ("Y", "y"), ("Width", "width"), ("Height", "height") }, ("", "rect")));
        On("RectFromMinMax", s => Several(s, "RectFromMinMax", null, new[] { ("Min", "min"), ("Max", "max") }, ("", "rect")));
        On("RectFromPositionSize", s => Several(s, "RectFromPositionSize", null, new[] { ("Position", "position"), ("Size", "size") }, ("", "rect")));
        On("RectToXYWH", s => Several(s, "SplitRectXYWH", null, new[] { ("Rect", "rect") },
            ("X", "x"), ("Y", "y"), ("Width", "width"), ("Height", "height")));
        On("RectToMinMax", s => Several(s, "SplitRectMinMax", null, new[] { ("Rect", "rect") }, ("Min", "min"), ("Max", "max")));
        On("RectToPositionSize", s => Several(s, "SplitRectPositionSize", null, new[] { ("Rect", "rect") }, ("Position", "position"), ("Size", "size")));
        On("ClipRect", s => Several(s, "ClipRect", null, new[] { ("Rect", "rect"), ("Mask", "mask") }, ("", "clipped")));
        On("EncapsulateRect", s => Several(s, "EncapsulateRect", "rect,rect", new[] { ("A", "a"), ("B", "b") }, ("", "union")));
        On("TranslateRect", s => Several(s, "TranslateRect", null, new[] { ("Rect", "rect"), ("Offset", "offset") }, ("", "moved")));

        On("Empty", s => One(s, "EmptyBounds", null, "bounds"));
        On("FromCenterSize", s => Several(s, "BoundsFromCenterSize", null, new[] { ("Center", "center"), ("Size", "size") }, ("", "bounds")));
        On("EncapsulateBounds", s => Several(s, "EncapsulateBounds", "bounds,bounds", new[] { ("Bounds", "a"), ("OtherBounds", "b") }, ("", "bounds")));
        On("EncapsulatePoint", s => Several(s, "EncapsulateBounds", "bounds,float3", new[] { ("Bounds", "bounds"), ("Point", "point") }, ("", "grown")));
        On("BoundingBoxProperties", s =>
        {
            if (s.IsRead("Min") || s.IsRead("Max") || s.IsRead("Center") || s.IsRead("Size"))
                Several(s, "BoundsParts", null, new[] { ("Bounds", "bounds") }, ("Min", "min"), ("Max", "max"), ("Center", "center"), ("Size", "size"));
            if (s.IsRead("Valid") || s.IsRead("Empty"))
                Several(s, "BoundsState", null, new[] { ("Bounds", "bounds") }, ("Valid", "valid"), ("Empty", "empty"));
        });
        // an unwired space is the world in both
        On("TransformBounds", s =>
        {
            string node = s.Add("ConvertBounds");
            s.In("Bounds", node, "bounds", Zero);
            if (s.Wired("SourceSpace"))
                s.In("SourceSpace", node, "from");
            if (s.Wired("TargetSpace"))
                s.In("TargetSpace", node, "to");
            s.Out("", node, "converted");
        });
        On("ComputeBoundingBox", s =>
        {
            string node = s.Add("ComputeBounds");
            s.In("Instance", node, "slot");
            if (s.Wired("CoordinateSpace"))
                s.In("CoordinateSpace", node, "space");
            s.In("IncludeInactive", node, "includeInactive", Zero);
            s.In("OnlyWithTag", node, "tag");
            s.Out("", node, "bounds");
        });

        On("TorqueEstimate", s => Several(s, "SpinRotation", null,
            new[] { ("InitialTorque", "angularVelocity"), ("Drag", "drag"), ("Time", "seconds") }, ("", "rotation")));
        On("TrajectoryPosition", s => Several(s, "TrajectoryPosition", null,
            new[] { ("InitialVelocity", "launchVelocity"), ("Gravity", "gravity"), ("Drag", "drag"), ("Time", "seconds") }, ("", "offset")));

        Harmonics();
    }

    private static void One(PackageNodeScope s, string ours, string? signature, string output, params (string Theirs, string Ours, object Unwired)[] inputs)
    {
        string node = s.Add(ours, signature);
        foreach (var (theirs, port, unwired) in inputs)
            s.In(theirs, node, port, unwired);
        s.Out("", node, output);
    }

    // every input reads zero unwired, "" output name = the node itself
    private static void Several(PackageNodeScope s, string ours, string? signature, (string Theirs, string Ours)[] inputs,
        params (string Theirs, string Ours)[] outputs)
    {
        string node = s.Add(ours, signature);
        foreach (var (theirs, port) in inputs)
            s.In(theirs, node, port, Zero);
        foreach (var (theirs, port) in outputs)
            s.Out(theirs, node, port);
    }

    private static void Harmonics()
    {
        for (int order = 1; order <= 4; order++)
        {
            int count = (order + 1) * (order + 1);
            int o = order;
            On($"PackSH{order}", s =>
            {
                if (HarmonicLane(s) is not { } lane)
                    return;
                string node = s.Add("PackSH", string.Join(",", Repeat(lane, count)));
                for (int i = 0; i < count; i++)
                    s.In($"SH{i}", node, $"sh{i}", Zero);
                s.Out("", node, "sh");
            });
            On($"UnpackSH{order}", s =>
            {
                if (HarmonicLane(s) is not { } lane)
                    return;
                string node = s.Add("UnpackSH", Harmonic(o, lane));
                s.In("SH", node, "sh", Zero);
                for (int i = 0; i < count; i++)
                    s.Out($"SH{i}", node, $"sh{i}");
            });
            On($"ScaleOrdersSH{order}", s =>
            {
                if (HarmonicLane(s) is not { } lane)
                    return;
                string node = s.Add("ScaleSHOrders", Harmonic(o, lane) + string.Concat(Repeat(",float", o + 1)));
                s.In("SH", node, "sh", Zero);
                for (int band = 0; band <= o; band++)
                    s.In($"Order{band}", node, $"band{band}", 1d);
                s.Out("", node, "scaled");
            });
        }
        // the package normalizes the direction first
        On("EvaluateSH", s =>
        {
            string? sh = s.Node.Args.Count > 0 ? HarmonicType(s.Node.Args[0]) : null;
            if (sh == null)
            {
                s.Fail("its harmonics type has no counterpart here");
                return;
            }
            string unit = s.Add("Normalize", "float3");
            s.In("Direction", unit, "vector", Zero);
            string node = s.Add("EvaluateSH", sh + ",float3");
            s.In("SH", node, "sh", Zero);
            s.Wire(unit, "result", node, "direction");
            s.Out("", node, "value");
        });
    }

    // our harmonics hold float3 or float. colour ones hold our color, which a wire clamps to 0..1, and harmonics go below 0
    private static string? HarmonicLane(PackageNodeScope s)
    {
        string? lane = s.Node.Args.Count > 0 ? s.Node.Args[0] : null;
        if (lane is "float3" or "float")
            return lane;
        s.Fail($"harmonics of {lane ?? "this type"} have no counterpart here");
        return null;
    }

    private static string Harmonic(int order, string lane) => lane == "float" ? $"sh{order}f" : $"sh{order}";

    // maps "SphericalHarmonicsL2<float3>" to ours
    private static string? HarmonicType(string arg)
    {
        const string prefix = "SphericalHarmonicsL";
        if (!arg.StartsWith(prefix, StringComparison.Ordinal) || arg.Length < prefix.Length + 4 || arg[prefix.Length] is < '1' or > '4')
            return null;
        string lane = arg[(prefix.Length + 2)..^1];
        int order = arg[prefix.Length] - '0';
        return lane is "float3" or "float" ? Harmonic(order, lane) : null;
    }
}
