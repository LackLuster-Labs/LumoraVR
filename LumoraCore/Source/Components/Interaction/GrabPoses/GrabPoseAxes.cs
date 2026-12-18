// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// the slide and turn the pose editor draws over the item while its tickbox is on: a straight arrow along the slide with
// a stop at each end and the rest of the item faint, a curved arrow round the turn axis and that axis dashed through
// the middle. local slots under the editor like the ghost hand, only the builder sees them and they go with it - xlinka
internal sealed class GrabPoseAxes
{
    private static readonly colorHDR SlideTint = new(0.62f, 0.55f, 1f, 0.95f);
    private static readonly colorHDR TurnTint = new(0.25f, 0.85f, 0.8f, 0.95f);
    private const float Shaft = 0.0028f;
    private const float Faint = 0.0015f;
    private const float HeadRadius = 0.009f;
    private const float HeadLength = 0.024f;
    private const float StopRadius = 0.009f;
    private const int Dashes = 10;
    // degrees, a full turn still leaves a gap so the arrow heads read
    private const float MostArc = 340f;
    // a hand sitting on the turn axis only twists, the arrow then goes round it this far out
    private const float LeastArc = 0.035f;

    private readonly Slot _root;
    private readonly CylinderMesh _slideMesh, _wholeMesh, _dashMesh;
    private readonly BentTubeMesh _arcMesh;
    private readonly Slot _slide, _whole, _arc;
    private readonly Slot[] _slideHeads = new Slot[2];
    private readonly Slot[] _turnHeads = new Slot[2];
    private readonly Slot[] _stops = new Slot[2];
    private readonly Slot[] _dashes = new Slot[Dashes];

    public GrabPoseAxes(Slot root)
    {
        _root = root;
        var slidePaint = Paint(SlideTint);
        var faintPaint = Paint(new colorHDR(SlideTint.r, SlideTint.g, SlideTint.b, 0.35f));
        var turnPaint = Paint(TurnTint);

        var head = root.AttachComponent<ConeMesh>();
        head.BottomRadius.Value = HeadRadius;
        head.TopRadius.Value = 0f;
        head.Height.Value = HeadLength;
        head.Segments.Value = 14;
        var stop = root.AttachComponent<CylinderMesh>();
        stop.Radius.Value = StopRadius;
        stop.Height.Value = 0.0025f;
        stop.Segments.Value = 16;
        _slideMesh = Tube(Shaft);
        _wholeMesh = Tube(Faint);
        _dashMesh = Tube(Faint);
        _arcMesh = root.AttachComponent<BentTubeMesh>();
        _arcMesh.Radius.Value = Shaft;
        _arcMesh.Sides.Value = 8;
        _arcMesh.Segments.Value = 36;

        _slide = Piece("Slide", _slideMesh, slidePaint);
        _whole = Piece("Whole", _wholeMesh, faintPaint);
        _arc = Piece("Turn", _arcMesh, turnPaint);
        for (int i = 0; i < 2; i++)
        {
            _slideHeads[i] = Piece("Slide Head", head, slidePaint);
            _stops[i] = Piece("Stop", stop, slidePaint);
            _turnHeads[i] = Piece("Turn Head", head, turnPaint);
        }
        for (int i = 0; i < Dashes; i++)
            _dashes[i] = Piece("Turn Axis", _dashMesh, turnPaint);
        Show(false);
    }

    private UnlitOverlayMaterial Paint(colorHDR tint)
    {
        var paint = _root.AttachComponent<UnlitOverlayMaterial>();
        paint.UseVertexColor.Value = false;
        paint.BlendMode.Value = BlendMode.Alpha;
        paint.BaseColor.Value = tint;
        paint.HiddenColor.Value = new colorHDR(tint.r, tint.g, tint.b, tint.a * 0.5f);
        return paint;
    }

    private CylinderMesh Tube(float radius)
    {
        var tube = _root.AttachComponent<CylinderMesh>();
        tube.Radius.Value = radius;
        tube.Segments.Value = 8;
        return tube;
    }

    private Slot Piece(string name, Component mesh, MaterialProvider paint)
    {
        var slot = _root.AddSlot(name);
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = paint;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        return slot;
    }

    public bool Shown => _root is { IsDestroyed: false } && _root.ActiveSelf.Value;

    public void Show(bool shown)
    {
        if (!_root.IsDestroyed && _root.ActiveSelf.Value != shown)
            _root.ActiveSelf.Value = shown;
    }

    // world space. the hand, the slide line through it with how far it goes either way and the whole item along it, the
    // turn round its axis through its centre in degrees, how far the dashed axis reaches either way, the users size
    public void Draw(float3 hand, float3 along, float min, float max, float wholeMin, float wholeMax,
        float3 turnAxis, float3 turnCentre, float turnMin, float turnMax, float axisReach, float size)
    {
        bool slides = max - min > 1e-4f && along.LengthSquared > 1e-8f;
        if (slides)
            along = along.Normalized;
        float head = HeadLength * size;
        Put(_slide, slides);
        Put(_whole, slides && wholeMax - wholeMin > max - min + 0.005f);
        for (int i = 0; i < 2; i++)
        {
            Put(_slideHeads[i], slides);
            Put(_stops[i], slides);
        }
        if (slides)
        {
            var from = hand + along * min;
            var to = hand + along * max;
            Line(_slide, _slideMesh, from, to, Shaft * size);
            if (_whole.ActiveSelf.Value)
                Line(_whole, _wholeMesh, hand + along * wholeMin, hand + along * wholeMax, Faint * size);
            Point(_slideHeads[0], from - along * (head * 0.5f), -along, size);
            Point(_slideHeads[1], to + along * (head * 0.5f), along, size);
            Point(_stops[0], from, along, size);
            Point(_stops[1], to, along, size);
        }

        bool turns = turnMax - turnMin > 0.01f && turnAxis.LengthSquared > 1e-8f;
        var n = turns ? turnAxis.Normalized : float3.Up;
        var middle = turnCentre + n * float3.Dot(hand - turnCentre, n);
        var outward = hand - middle;
        float radius = outward.Length;
        if (radius < LeastArc * size)
        {
            var across = float3.Cross(n, MathF.Abs(n.y) < 0.9f ? float3.Up : float3.Right);
            outward = (radius > 1e-5f ? outward / radius : across.Normalized) * (LeastArc * size);
            radius = LeastArc * size;
        }
        Put(_arc, turns);
        for (int i = 0; i < 2; i++)
            Put(_turnHeads[i], turns);
        for (int i = 0; i < Dashes; i++)
            Put(_dashes[i], turns);
        if (!turns)
            return;
        float span = MathF.Min(turnMax - turnMin, MostArc);
        float first = turnMax - turnMin > MostArc ? (turnMin + turnMax - span) * 0.5f : turnMin;
        var start = middle + floatQ.AxisAngle(n, first * GrabPoseMath.ToRadians) * outward;
        var end = middle + floatQ.AxisAngle(n, (first + span) * GrabPoseMath.ToRadians) * outward;
        // the tube starts at its origin going +Y and bends toward +X, so +Y is the way the turn runs and +X the middle
        var ahead = float3.Cross(n, start - middle).Normalized;
        var inward = (middle - start) / radius;
        var stand = HandPoseHelper.FromToRotation(float3.Up, ahead);
        var lie = HandPoseHelper.FromToRotation(stand * float3.Right, inward, ahead);
        _arc.GlobalPosition = start;
        _arc.GlobalRotation = (lie * stand).Normalized;
        Scale(_arc, 1f);
        Set(_arcMesh.BendRadius, radius);
        Set(_arcMesh.Angle, span);
        Set(_arcMesh.Radius, Shaft * size);
        var leaving = float3.Cross(n, end - middle).Normalized;
        Point(_turnHeads[0], start - ahead * (head * 0.5f), -ahead, size);
        Point(_turnHeads[1], end + leaving * (head * 0.5f), leaving, size);
        // the axis dashed, a dash and a gap each step
        float step = axisReach * 2f / Dashes;
        for (int i = 0; i < Dashes; i++)
        {
            float a = -axisReach + step * i;
            Line(_dashes[i], null, middle + n * a, middle + n * (a + step * 0.6f), Faint * size);
        }
        Set(_dashMesh.Height, step * 0.6f);
        Set(_dashMesh.Radius, Faint * size);
    }

    private static void Put(Slot slot, bool shown)
    {
        if (slot.ActiveSelf.Value != shown)
            slot.ActiveSelf.Value = shown;
    }

    private static void Line(Slot slot, CylinderMesh? mesh, float3 from, float3 to, float radius)
    {
        var span = to - from;
        slot.GlobalPosition = (from + to) * 0.5f;
        slot.GlobalRotation = HandPoseHelper.FromToRotation(float3.Up, span);
        Scale(slot, 1f);
        if (mesh == null)
            return;
        Set(mesh.Height, span.Length);
        Set(mesh.Radius, radius);
    }

    private static void Point(Slot slot, float3 at, float3 way, float size)
    {
        slot.GlobalPosition = at;
        slot.GlobalRotation = HandPoseHelper.FromToRotation(float3.Up, way);
        Scale(slot, size);
    }

    private static void Scale(Slot slot, float size)
    {
        var scale = new float3(size, size, size);
        if ((slot.GlobalScale - scale).LengthSquared > 1e-10f)
            slot.GlobalScale = scale;
    }

    private static void Set(Sync<float> field, float value)
    {
        if (MathF.Abs(field.Value - value) > 1e-5f)
            field.Value = value;
    }

    public void Destroy()
    {
        if (!_root.IsDestroyed)
            _root.Destroy();
    }
}
