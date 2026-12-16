// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Interaction;

// the hand the pose editor shows on an item, with its grab handles. drawn solid in front, the part inside or
// behind the item shows through. all local slots, so its never synced or saved - xlinka
internal sealed class GhostHand
{
    private static readonly colorHDR Left = new(0.45f, 0.75f, 1f, 1f);
    private static readonly colorHDR Right = new(1f, 0.6f, 0.4f, 1f);
    private static readonly colorHDR Spare = new(0.36f, 0.36f, 0.42f, 1f);

    private readonly Slot _root;
    private readonly Part _posed;
    private readonly Part _spare;
    private readonly Part _palm;
    private readonly Dictionary<FingerType, Handle> _tips = new();
    private readonly Slot _rod;
    private readonly CylinderMesh _rodMesh;

    private readonly float3[] _world = HandPoseHelper.NewPositions();
    private readonly List<float3> _joints = new();
    private readonly List<float> _radii = new();
    private readonly List<(int, int)> _bones = new();

    public readonly Handle Palm;

    private sealed class Part
    {
        public HandSkeletonMesh Mesh = null!;
        public UnlitFresnelMaterial Skin = null!;
        public UnlitFresnelOverlayMaterial Behind = null!;
        public colorHDR Tint;
    }

    public sealed class Handle
    {
        public Slot Slot = null!;
        public Grabbable Grab = null!;
        public MeshRenderer? Ball;
        public UnlitOverlayMaterial? Paint;
        public bool Held;
    }

    public GhostHand(Slot root)
    {
        _root = root;
        _posed = Skin("Fingers");
        _spare = Skin("Rest");
        _palm = Skin("Hand");

        Palm = new Handle { Slot = root.AddSlot("Palm") };
        Take(Palm, 7);
        foreach (var type in HandPoseHelper.Fingers)
            _tips[type] = Tip(type);

        _rod = root.AddSlot("Slide");
        _rodMesh = _rod.AttachComponent<CylinderMesh>();
        _rodMesh.Segments.Value = 10;
        _rodMesh.Radius.Value = 0.0025f;
        var rod = _rod.AttachComponent<MeshRenderer>();
        rod.Mesh.Target = _rodMesh;
        rod.ShadowCastMode.Value = ShadowCastMode.Off;
        var paint = _rod.AttachComponent<UnlitOverlayMaterial>();
        paint.UseVertexColor.Value = false;
        paint.BlendMode.Value = BlendMode.Alpha;
        paint.BaseColor.Value = new colorHDR(1f, 0.8f, 0.35f, 0.9f);
        paint.HiddenColor.Value = new colorHDR(1f, 0.8f, 0.35f, 0.55f);
        rod.Material.Target = paint;
        _rod.ActiveSelf.Value = false;
    }

    private Part Skin(string name)
    {
        var slot = _root.AddSlot(name);
        var part = new Part { Mesh = slot.AttachComponent<HandSkeletonMesh>() };
        part.Mesh.SphereSegments.Value = 16;
        part.Mesh.SphereRings.Value = 12;
        part.Mesh.TubeSegments.Value = 16;
        part.Skin = slot.AttachComponent<UnlitFresnelMaterial>();
        part.Skin.BlendMode.Value = BlendMode.Opaque;
        part.Skin.FresnelExponent.Value = 1.2f;
        Draws(slot, part.Mesh, part.Skin);
        part.Behind = slot.AttachComponent<UnlitFresnelOverlayMaterial>();
        part.Behind.FresnelExponent.Value = 1.2f;
        part.Behind.FacingColor.Value = part.Behind.EdgeColor.Value = new colorHDR(0f, 0f, 0f, 0f);
        // metres, thicker than a finger so its own far side never counts as hidden
        part.Behind.OcclusionBias.Value = 0.02f;
        Draws(slot, part.Mesh, part.Behind);
        return part;
    }

    private static void Draws(Slot slot, HandSkeletonMesh mesh, MaterialProvider material)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private static void Tint(Part part, colorHDR tint)
    {
        if (part.Tint == tint)
            return;
        part.Tint = tint;
        part.Skin.FacingColor.Value = new colorHDR(tint.r * 0.42f, tint.g * 0.42f, tint.b * 0.42f, 1f);
        part.Skin.EdgeColor.Value = tint;
        part.Behind.HiddenFacingColor.Value = new colorHDR(tint.r, tint.g, tint.b, 0.1f);
        part.Behind.HiddenEdgeColor.Value = new colorHDR(tint.r, tint.g, tint.b, 0.4f);
    }

    private static void Take(Handle handle, int priority)
    {
        var slot = handle.Slot;
        var grab = slot.AttachComponent<Grabbable>();
        grab.Scalable.Value = false;
        grab.KeepMomentum.Value = false;
        grab.ReturnToParent.Value = true;
        grab.GrabPriority.Value = priority;
        grab.InteractionPriority.Value = priority;
        handle.Grab = grab;
        // a trigger, nothing bumps it and a grab or a beam still finds it
        var collider = slot.AttachComponent<SphereCollider>();
        collider.Type.Value = ColliderType.Trigger;
    }

    private Handle Tip(FingerType type)
    {
        var handle = new Handle { Slot = _root.AddSlot(type + " tip") };
        Take(handle, 9);
        var mesh = handle.Slot.AttachComponent<SphereMesh>();
        mesh.Radius.Value = 0.0105f;
        mesh.Segments.Value = 14;
        mesh.Rings.Value = 10;
        handle.Slot.GetComponent<SphereCollider>()!.Radius.Value = 0.0135f;
        handle.Ball = handle.Slot.AttachComponent<MeshRenderer>();
        handle.Ball.Mesh.Target = mesh;
        handle.Ball.ShadowCastMode.Value = ShadowCastMode.Off;
        handle.Paint = handle.Slot.AttachComponent<UnlitOverlayMaterial>();
        handle.Paint.UseVertexColor.Value = false;
        handle.Paint.BlendMode.Value = BlendMode.Alpha;
        handle.Ball.Material.Target = handle.Paint;
        return handle;
    }

    public Handle TipOf(FingerType type) => _tips[type];

    public void Show(bool shown)
    {
        if (_root.ActiveSelf.Value != shown)
            _root.ActiveSelf.Value = shown;
    }

    // a handle that is being held stays in the hand
    public void Pose(Chirality side, in GrabPoseMath.Place world, floatQ[] joints, int fingers, int handles, bool placesHand, float size)
    {
        var hand = new GripFingers(side, in world, size);
        hand.Place(joints, _world);
        var tint = side == Chirality.Left ? Left : Right;
        Tint(_posed, tint);
        Tint(_spare, Spare);
        Tint(_palm, placesHand ? tint : Spare);
        DrawFingers(_posed.Mesh, fingers, size);
        DrawFingers(_spare.Mesh, ~fingers & GrabPoseMath.AllFingers, size);
        DrawPalm(hand.Wrist, size);

        var scale = new float3(size, size, size);
        if (!Palm.Held)
        {
            Palm.Slot.GlobalPosition = world.Position;
            Palm.Slot.GlobalRotation = world.Rotation;
        }
        Put(Palm.Slot, scale);
        var grip = Palm.Slot.GetComponent<SphereCollider>()!;
        // the collider sits in the middle of the palm, the handle slot itself is on the knuckle
        var middle = GrabPoseMath.ModelKnuckle(side) * -0.45f;
        if (!grip.Offset.Value.Equals(middle))
            grip.Offset.Value = middle;
        if (grip.Radius.Value != 0.046f)
            grip.Radius.Value = 0.046f;
        Palm.Grab.AllowGrab.Value = placesHand;

        foreach (var type in HandPoseHelper.Fingers)
        {
            var tip = _tips[type];
            bool posed = (handles & 1 << (int)type) != 0;
            if (tip.Slot.ActiveSelf.Value != (posed || tip.Held))
                tip.Slot.ActiveSelf.Value = posed || tip.Held;
            Put(tip.Slot, scale);
            if (!tip.Held)
                tip.Slot.GlobalPosition = _world[HandPoseHelper.IndexOf(type, FingerSegmentType.Tip)];
            var fill = tint;
            float strength = tip.Held ? 1f : 0.85f;
            var shown = new colorHDR(fill.r * strength + 0.15f, fill.g * strength + 0.15f, fill.b * strength + 0.15f, tip.Held ? 1f : 0.9f);
            if (tip.Paint!.BaseColor.Value != shown)
            {
                tip.Paint.BaseColor.Value = shown;
                tip.Paint.HiddenColor.Value = new colorHDR(shown.r, shown.g, shown.b, 0.45f);
            }
        }
    }

    private static void Put(Slot slot, float3 scale)
    {
        if ((slot.GlobalScale - scale).LengthSquared > 1e-10f)
            slot.GlobalScale = scale;
    }

    private int Add(float3 at, float radius)
    {
        _joints.Add(at);
        _radii.Add(radius);
        return _joints.Count - 1;
    }

    private float3 At(FingerType type, FingerSegmentType segment) => _world[HandPoseHelper.IndexOf(type, segment)];

    private void DrawFingers(HandSkeletonMesh mesh, int fingers, float size)
    {
        foreach (var type in HandPoseHelper.Fingers)
        {
            if ((fingers & 1 << (int)type) == 0)
                continue;
            float thick = GripFingers.Thick(type) * size;
            int last = -1;
            for (var segment = type == FingerType.Thumb ? FingerSegmentType.Metacarpal : FingerSegmentType.Proximal; segment <= FingerSegmentType.Tip; segment++)
            {
                if (!type.IsValidFinger(segment))
                    continue;
                float narrow = segment == FingerSegmentType.Tip ? 0.9f : segment == FingerSegmentType.Distal ? 0.98f : 1.08f;
                int next = Add(At(type, segment), thick * narrow);
                if (last >= 0)
                    _bones.Add((last, next));
                last = next;
            }
        }
        Write(mesh, 0.0083f * size);
    }

    private void DrawPalm(float3 wrist, float size)
    {
        const float thick = 0.0125f;
        int root = Add(wrist, 0.0165f * size);
        int lastLow = -1, lastHalf = -1, lastHigh = -1;
        for (var type = FingerType.Index; type <= FingerType.Pinky; type++)
        {
            var foot = At(type, FingerSegmentType.Metacarpal);
            var knuckle = At(type, FingerSegmentType.Proximal);
            int low = Add(foot, thick * size), half = Add((foot + knuckle) * 0.5f, thick * size), high = Add(foot + (knuckle - foot) * 0.96f, thick * 0.86f * size);
            _bones.Add((root, low));
            _bones.Add((low, half));
            _bones.Add((half, high));
            if (lastLow >= 0)
            {
                _bones.Add((lastLow, low));
                _bones.Add((lastHalf, half));
                _bones.Add((lastHigh, high));
                _bones.Add((lastLow, half));
                _bones.Add((lastHalf, high));
                _bones.Add((lastHalf, low));
                _bones.Add((lastHigh, half));
            }
            (lastLow, lastHalf, lastHigh) = (low, half, high);
        }
        var thumb = At(FingerType.Thumb, FingerSegmentType.Metacarpal);
        var joint = At(FingerType.Thumb, FingerSegmentType.Proximal);
        int ball = Add(thumb + (joint - thumb) * 0.35f, 0.0145f * size);
        int side = Add((At(FingerType.Index, FingerSegmentType.Metacarpal) + At(FingerType.Index, FingerSegmentType.Proximal)) * 0.5f, thick * size);
        _bones.Add((root, ball));
        _bones.Add((ball, side));
        Write(_palm.Mesh, 0.0124f * size);
    }

    private void Write(HandSkeletonMesh mesh, float bone)
    {
        var space = mesh.Slot;
        for (int i = 0; i < _joints.Count; i++)
            _joints[i] = space.GlobalPointToLocal(_joints[i]);
        bool any = _joints.Count > 0;
        if (space.ActiveSelf.Value != any)
            space.ActiveSelf.Value = any;
        if (any)
            mesh.SetPose(CollectionsMarshal.AsSpan(_joints), CollectionsMarshal.AsSpan(_radii), CollectionsMarshal.AsSpan(_bones), bone);
        _joints.Clear();
        _radii.Clear();
        _bones.Clear();
    }

    public void Rail(bool shown, float3 from, float3 to, float size)
    {
        var span = to - from;
        float length = span.Length;
        shown &= length > 1e-4f;
        if (_rod.ActiveSelf.Value != shown)
            _rod.ActiveSelf.Value = shown;
        if (!shown)
            return;
        _rod.GlobalPosition = (from + to) * 0.5f;
        _rod.GlobalRotation = HandPoseHelper.FromToRotation(float3.Up, span);
        if (MathF.Abs(_rodMesh.Height.Value - length) > 1e-4f)
            _rodMesh.Height.Value = length;
        if (_rodMesh.Radius.Value != 0.0025f * size)
            _rodMesh.Radius.Value = 0.0025f * size;
    }

    // a held handle is parented to the hand, destroying the root alone would leave it behind
    public void Destroy()
    {
        foreach (var tip in _tips.Values)
            if (tip.Slot is { IsDestroyed: false } ball)
                ball.Destroy();
        if (Palm.Slot is { IsDestroyed: false } palm)
            palm.Destroy();
        if (!_root.IsDestroyed)
            _root.Destroy();
    }
}
