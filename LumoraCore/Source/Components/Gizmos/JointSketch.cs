// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// draws a joint for its gizmo and for the joint tools preview before the joint exists. world space - xlinka
public struct JointSketch
{
    public static readonly color Tint = new(0.62f, 0.66f, 1f, 0.95f);
    private static readonly color Soft = new(0.62f, 0.66f, 1f, 0.4f);
    private static readonly color NowTint = new(1f, 0.85f, 0.35f, 0.95f);

    public JointLook Look;

    // joint frame when it was linked, up is the joint axis
    public float3 Home;
    public floatQ HomeTurn;

    // Pivot = where the pivot is now, Gone = how far it turned or slid since, degrees or metres
    public float3 Pivot;
    public float Gone;

    public float3 Body;
    public float3 Other;
    public bool ToWorld;

    public bool Limited;
    public float Lower;
    public float Upper;

    // swing limit of a ball joint in degrees, max length of a distance joint in metres
    public float Most;

    public static JointSketch Of(PhysicsJoint joint)
    {
        var sketch = new JointSketch();
        joint.JointPose(out sketch.Pivot, out _);
        joint.ConnectedPose(out sketch.Home, out sketch.HomeTurn);
        sketch.Body = (joint.Body?.Slot ?? joint.Slot).GlobalPosition;
        var other = joint.OtherSlot;
        sketch.ToWorld = other == null;
        sketch.Other = other?.GlobalPosition ?? sketch.Home;
        switch (joint)
        {
            case HingeJoint hinge:
                sketch.Look = JointLook.Hinge;
                sketch.Limited = hinge.UseLimits.Value && hinge.LowerAngle.Value <= hinge.UpperAngle.Value;
                sketch.Lower = hinge.LowerAngle.Value;
                sketch.Upper = hinge.UpperAngle.Value;
                sketch.Gone = hinge.Angle;
                break;
            case SliderJoint slider:
                sketch.Look = JointLook.Slider;
                sketch.Limited = slider.UseLimits.Value && slider.LowerLimit.Value <= slider.UpperLimit.Value;
                sketch.Lower = slider.LowerLimit.Value;
                sketch.Upper = slider.UpperLimit.Value;
                sketch.Gone = slider.Slide;
                break;
            case BallJoint ball:
                sketch.Look = JointLook.Ball;
                sketch.Most = System.Math.Clamp(ball.SwingLimit.Value, 0f, 180f);
                break;
            case FixedJoint:
                sketch.Look = JointLook.Fixed;
                break;
            case DistanceJoint distance:
                sketch.Look = JointLook.Distance;
                distance.Ends(out sketch.Pivot, out sketch.Home);
                sketch.Most = distance.MaxDistance.Value;
                break;
            default:
                sketch.Look = JointLook.Free;
                break;
        }
        return sketch;
    }

    public readonly float Size
    {
        get
        {
            float reach = MathF.Max(float3.Distance(Body, Home), ToWorld ? 0f : float3.Distance(Other, Home));
            return float.IsFinite(reach) ? System.Math.Clamp(reach * 0.6f, 0.12f, 0.6f) : 0.12f;
        }
    }

    // drawn round the pivot with the axis up, then turned into the world
    public readonly void Draw(GizmoWireBuilder into)
    {
        var wire = new GizmoWireBuilder { Tint = Tint };
        var home = Home;
        var turn = HomeTurn.Normalized;
        var back = turn.Inverse;
        float size = Size;
        var pivot = back * (Pivot - home);
        var body = back * (Body - home);
        var other = back * (Other - home);

        wire.Tint = Soft;
        wire.Line(body, pivot);
        wire.Cross(body, size * 0.06f);
        if (ToWorld)
            wire.Box(float3.Zero, float3.One * size * 0.14f);
        else if (Look != JointLook.Distance)
        {
            wire.Line(float3.Zero, other);
            wire.Cross(other, size * 0.06f);
        }
        wire.Tint = Tint;
        switch (Look)
        {
            case JointLook.Hinge:
                DrawHinge(wire, body - pivot, size);
                break;
            case JointLook.Slider:
                DrawSlider(wire, size);
                break;
            case JointLook.Ball:
                DrawBall(wire, size);
                break;
            case JointLook.Fixed:
                wire.Box(float3.Zero, float3.One * size * 0.3f);
                wire.Cross(float3.Zero, size * 0.15f);
                break;
            case JointLook.Distance:
                DrawDistance(wire, pivot, size);
                break;
            default:
                wire.Cross(float3.Zero, size * 0.5f);
                wire.Arrow(float3.Zero, float3.Up, size * 0.7f, size * 0.12f);
                break;
        }

        for (int i = 0; i + 1 < wire.Count; i += 2)
        {
            into.Tint = wire.Colors[i];
            into.Line(home + turn * wire.Vertices[i], home + turn * wire.Vertices[i + 1]);
        }
    }

    // angle zero points at where the body was when it was linked
    private readonly void DrawHinge(GizmoWireBuilder wire, float3 toBody, float size)
    {
        wire.Arrow(float3.Up * (-size * 0.55f), float3.Up, size * 1.1f, size * 0.16f);
        var zero = new float3(toBody.x, 0f, toBody.z);
        zero = zero.LengthSquared > 1e-6f ? floatQ.AxisAngle(float3.Up, -Gone * Radians) * zero.Normalized : float3.Right;
        var across = float3.Cross(float3.Up, zero);
        float radius = size * 0.5f;
        if (Limited)
        {
            float from = Lower * Radians, sweep = (Upper - Lower) * Radians;
            int parts = System.Math.Max(6, (int)(MathF.Abs(sweep) * 8f));
            wire.Arc(float3.Zero, zero, across, radius, from, sweep, parts);
            wire.Line(float3.Zero, Round(zero, across, from) * radius);
            wire.Line(float3.Zero, Round(zero, across, from + sweep) * radius);
        }
        else
            wire.Circle(float3.Zero, float3.Up, radius);
        wire.Tint = NowTint;
        wire.Line(float3.Zero, Round(zero, across, Gone * Radians) * radius * 1.15f);
    }

    private readonly void DrawSlider(GizmoWireBuilder wire, float size)
    {
        float head = size * 0.14f;
        if (Limited)
        {
            var low = float3.Up * Lower;
            var high = float3.Up * Upper;
            wire.Line(low, high);
            wire.Box(low, new float3(head, 0f, head));
            wire.Box(high, new float3(head, 0f, head));
            if (Upper - Lower > head * 3f)
            {
                wire.Arrow(high - float3.Up * head * 1.5f, float3.Up, head * 1.5f, head);
                wire.Arrow(low + float3.Up * head * 1.5f, float3.Down, head * 1.5f, head);
            }
        }
        else
        {
            wire.Arrow(float3.Zero, float3.Up, size * 0.7f, head);
            wire.Arrow(float3.Zero, float3.Down, size * 0.7f, head);
        }
        wire.Tint = NowTint;
        wire.Box(float3.Up * Gone, new float3(head * 0.7f, head * 0.35f, head * 0.7f));
    }

    private readonly void DrawBall(GizmoWireBuilder wire, float size)
    {
        wire.Sphere(float3.Zero, size * 0.16f, 20);
        if (Most >= 179.5f)
            return;
        float reach = size * 0.7f, swing = Most * Radians;
        wire.Line(float3.Zero, float3.Up * reach);
        int parts = System.Math.Max(4, (int)(swing * 10f));
        wire.Arc(float3.Zero, float3.Up, float3.Right, reach, -swing, swing * 2f, parts);
        wire.Arc(float3.Zero, float3.Up, float3.Forward, reach, -swing, swing * 2f, parts);
        wire.Circle(float3.Up * (reach * MathF.Cos(swing)), float3.Up, reach * MathF.Sin(swing), 28);
        for (int i = 0; i < 4; i++)
        {
            float round = i * MathF.PI * 0.5f;
            wire.Line(float3.Zero, float3.Up * (reach * MathF.Cos(swing))
                + new float3(MathF.Cos(round), 0f, MathF.Sin(round)) * (reach * MathF.Sin(swing)));
        }
    }

    private readonly void DrawDistance(GizmoWireBuilder wire, float3 here, float size)
    {
        wire.Line(here, float3.Zero);
        wire.Cross(here, size * 0.1f);
        wire.Cross(float3.Zero, size * 0.1f);
        float length = here.Length;
        if (!(Most > length + 0.005f) || !float.IsFinite(Most) || length < 1e-4f)
            return;
        wire.Tint = Soft;
        var end = here * (Most / length);
        wire.Line(here, end);
        wire.Box(end, float3.One * size * 0.08f);
    }

    private static float3 Round(in float3 zero, in float3 across, float angle) => zero * MathF.Cos(angle) + across * MathF.Sin(angle);

    private const float Radians = MathF.PI / 180f;
}
