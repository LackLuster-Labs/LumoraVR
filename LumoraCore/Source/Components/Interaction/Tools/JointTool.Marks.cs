// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Gizmos;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// aiming visuals, only on this machine and gone with the tool
public sealed partial class JointTool
{
    private const double SayFor = 2.5;
    private const double MadeFor = 1.6;
    private const double LookEvery = 0.25;

    private Slot? _marks;
    private ScriptDrawingMesh? _lines;
    private TextRenderer? _words;
    private readonly GizmoWireBuilder _wire = new();
    private readonly List<ScriptDrawnShape> _shapes = new();
    private readonly List<(float3 A, float3 B)> _edges = new();
    private readonly List<PhysicsJoint> _joints = new();
    private PhysicsJoint? _pointed;
    private RigidBody? _joinedTo;
    private double _lookedAt = double.NegativeInfinity;
    private Slot? _boxOf;
    private BoundingBox _box;
    private bool _boxFits;
    private PhysicsJoint? _made;
    private double _madeUntil;
    private string _said = string.Empty;
    private double _saidUntil;
    private ContextMenuPage? _asking;
    private string _question = string.Empty;
    private bool _drawn;

    public PhysicsJoint? Pointed => _pointed is { IsDestroyed: false } ? _pointed : _made is { IsDestroyed: false } && Now < _madeUntil ? _made : null;

    public string Words => _words is { IsDestroyed: false } && _drawn ? _words.Text.Value : string.Empty;

    public int LineCount => _shapes.Count;

    private double Now => World?.Time.TotalTime ?? 0.0;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Mine || EditingBlocked)
        {
            if (_drawn)
                ClearMarks();
            return;
        }
        Draw();
    }

    private void Say(string text)
    {
        _said = text;
        _saidUntil = Now + SayFor;
    }

    private void Show(PhysicsJoint joint)
    {
        _made = joint;
        _madeUntil = Now + MadeFor;
        _lookedAt = double.NegativeInfinity;
    }

    private void Draw()
    {
        _wire.Clear();
        string words = string.Empty;
        bool onPanel = ActiveTool?.Laser?.CurrentPointerTarget != null;
        bool found = Aim(out var end, drawn: false) && !onPanel;
        bool refused = found && Refuses(end.Thing, tell: false);
        var at = found ? end.Point : Tip;

        if (Picked is { } first)
        {
            _pointed = null;
            Outline(first, strong: true);
            var start = first.LocalPointToGlobal(_firstPoint);
            bool same = found && Same(new End { Thing = first, Body = RigidBody.Above(first) }, end);
            if (!onPanel && !same && !refused)
            {
                var landed = found ? end : new End { Point = start, Normal = first.GlobalRotation * _firstNormal };
                if (found && landed.Loose)
                    Outline(end.Thing!, strong: false);
                // with a wall picked first the second item is the one that moves
                bool turned = landed.Body != null && RigidBody.Above(first) == null;
                var mover = turned ? landed.Thing! : first;
                var holder = turned ? first : landed.Loose ? landed.Thing : null;
                if (turned && first.GetComponent<Grabbable>() is not { IsDestroyed: false })
                    holder = null;
                Preview(mover, holder, start, landed, turned).Draw(_wire);
                words = JointToolLocale.Does(Kind.Value, Named(mover)).Resolve() + "\n" + JointToolLocale.PressToJoin(Named(holder)).Resolve();
                if (HasArrow(Kind.Value))
                    words += "\n" + JointToolLocale.SwapHint.Resolve();
            }
            else if (same)
                words = JointToolLocale.SameThing.Resolve();
            else if (refused)
                words = JointToolLocale.NotYours(Named(end.Thing)).Resolve();
        }
        else if (found && !refused)
        {
            Find(end.Body, end.Point);
            if (_pointed is { IsDestroyed: false } joint)
            {
                JointSketch.Of(joint).Draw(_wire);
                words = Describe(joint) + "\n" + JointToolLocale.JoinedHint.Resolve();
            }
            else if (end.Loose)
            {
                Outline(end.Thing!, strong: false);
                words = JointToolLocale.Pick(JointToolLocale.Name(Kind.Value).Resolve(), Named(end.Thing)).Resolve();
            }
        }
        else
            _pointed = null;

        if (_made is { IsDestroyed: false } made && Now < _madeUntil && !ReferenceEquals(made, _pointed))
        {
            JointSketch.Of(made).Draw(_wire);
            if (words.Length == 0)
                words = Describe(made);
        }
        if (Now < _saidUntil)
            words = _said;
        if (_asking != null)
        {
            if (ContextMenuSystem.Of(World?.LocalUser?.Root?.Slot) is { IsShown: true } menu && ReferenceEquals(menu.CurrentPage, _asking))
                words = _question;
            else
                _asking = null;
        }
        Put(at, words);
    }

    private JointSketch Preview(Slot mover, Slot? holder, float3 start, in End end, bool turned)
    {
        var kind = Kind.Value;
        var axis = AxisFor(kind, mover, turned ? end.Normal : mover.GlobalRotation * _firstNormal, end.Normal, end.Point);
        var sketch = new JointSketch
        {
            Look = kind switch
            {
                JointToolKind.Slider => JointLook.Slider,
                JointToolKind.Ball => JointLook.Ball,
                JointToolKind.Fixed => JointLook.Fixed,
                JointToolKind.Distance => JointLook.Distance,
                _ => JointLook.Hinge,
            },
            Home = end.Point,
            HomeTurn = PhysicsJoint.Arc(float3.Up, axis),
            Pivot = kind == JointToolKind.Distance ? start : end.Point,
            Body = mover.GlobalPosition,
            Other = holder?.GlobalPosition ?? end.Point,
            ToWorld = holder == null,
            // the defaults a slider and a ball joint are made with, keep them in step
            Limited = kind == JointToolKind.Slider,
            Lower = -0.5f,
            Upper = 0.5f,
            Most = kind == JointToolKind.Ball ? 180f : float3.Distance(start, end.Point),
        };
        return sketch;
    }

    private void Find(RigidBody? body, float3 point)
    {
        if (body == null)
        {
            _pointed = null;
            _joinedTo = null;
            return;
        }
        if (!ReferenceEquals(body, _joinedTo) || Now - _lookedAt > LookEvery)
        {
            _joinedTo = body;
            _lookedAt = Now;
            JointGraph.On(body, _joints);
        }
        _pointed = null;
        float nearest = float.MaxValue;
        foreach (var joint in _joints)
        {
            if (joint.IsDestroyed)
                continue;
            joint.JointPose(out var pivot, out _);
            float away = float3.DistanceSquared(pivot, point);
            if (away >= nearest)
                continue;
            nearest = away;
            _pointed = joint;
        }
    }

    private void Outline(Slot thing, bool strong)
    {
        if (!ReferenceEquals(thing, _boxOf))
        {
            _boxOf = thing;
            _boxFits = SlotBoundsHelper.TryComputeLocalBounds(thing, out _box);
        }
        if (!_boxFits)
            return;
        _edges.Clear();
        ScriptDrawingShapes.BoxEdges(_box.Center, _box.Size, floatQ.Identity, _edges);
        _wire.Tint = strong ? new color(1f, 0.85f, 0.25f, 0.9f) : new color(1f, 1f, 1f, 0.45f);
        foreach (var (a, b) in _edges)
            _wire.Line(thing.LocalPointToGlobal(a), thing.LocalPointToGlobal(b));
    }

    private void Put(float3 at, string words)
    {
        if (_wire.Count == 0 && words.Length == 0)
        {
            if (_drawn)
                Hide();
            return;
        }
        if (Marks() is not { } marks || _lines == null || _words == null)
            return;
        var eye = World?.LocalUser?.Root?.HeadPosition ?? at + float3.Forward;
        float away = MathF.Max(0.2f, float3.Distance(eye, at));
        float thick = System.Math.Clamp(away * 0.0016f, 0.0012f, 0.03f);
        // only rebuilt when a line moved, a still hand draws the same mesh every frame
        bool changed = _shapes.Count != _wire.Count / 2;
        for (int i = 0, k = 0; i + 1 < _wire.Count; i += 2, k++)
        {
            var shape = ScriptDrawnShape.Segment(_wire.Vertices[i], _wire.Vertices[i + 1], _wire.Colors[i], thick);
            if (k >= _shapes.Count)
                _shapes.Add(shape);
            else if (_shapes[k] != shape)
                _shapes[k] = shape;
            else
                continue;
            changed = true;
        }
        if (_shapes.Count > _wire.Count / 2)
            _shapes.RemoveRange(_wire.Count / 2, _shapes.Count - _wire.Count / 2);
        if (changed)
            _lines.SetShapes(_shapes);

        var slot = _words.Slot;
        bool wordy = words.Length > 0;
        if (slot.ActiveSelf.Value != wordy)
            slot.ActiveSelf.Value = wordy;
        if (wordy)
        {
            if (_words.Text.Value != words)
                _words.Text.Value = words;
            _words.Size.Value = System.Math.Clamp(away * 0.018f, 0.012f, 0.4f);
            var toEye = eye - at;
            slot.LocalPosition.Value = at + float3.Up * (away * 0.1f) + (toEye.LengthSquared > 1e-6f ? toEye.Normalized * MathF.Min(0.1f, away * 0.3f) : float3.Zero);
            // text is readable from its +Z side
            toEye.y = 0f;
            if (toEye.LengthSquared > 1e-8f)
                slot.LocalRotation.Value = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toEye.x, toEye.z));
        }
        if (!marks.ActiveSelf.Value)
            marks.ActiveSelf.Value = true;
        _drawn = true;
    }

    private Slot? Marks()
    {
        if (_marks is { IsDestroyed: false })
            return _marks;
        if (World?.RootSlot is not { } root)
            return null;
        _marks = root.AddLocalSlot("Joint Tool Marks");
        _marks.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.EyesOnlyLayer;

        var lines = _marks.AddLocalSlot("Lines");
        _lines = lines.AttachComponent<ScriptDrawingMesh>();
        var material = lines.AttachComponent<UnlitOverlayMaterial>();
        material.UseVertexColor.Value = true;
        material.BaseColor.Value = colorHDR.White;
        material.HiddenColor.Value = new colorHDR(0.45f, 0.45f, 0.45f, 0.45f);
        var renderer = lines.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _lines;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var label = _marks.AddLocalSlot("Words");
        var font = label.AttachComponent<FontProvider>();
        font.URL.Value = ImportPanel.ResolveFontUrl(World) ?? DashTheme.FontRegular;
        _words = label.AttachComponent<TextRenderer>();
        _words.Font.Target = font;
        _words.Color.Value = DashTheme.Text;
        _words.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _words.VerticalAlign.Value = TextVerticalAlignment.Bottom;
        _words.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 0.95f);
        _words.OutlineThickness.Value = 1.5f;
        return _marks;
    }

    private void Hide()
    {
        _drawn = false;
        _shapes.Clear();
        if (_marks is { IsDestroyed: false } marks)
            marks.ActiveSelf.Value = false;
    }

    private void ClearMarks()
    {
        _drawn = false;
        _pointed = null;
        _made = null;
        _joinedTo = null;
        _boxOf = null;
        _joints.Clear();
        _shapes.Clear();
        if (_marks is { IsDestroyed: false })
            _marks.Destroy();
        _marks = null;
        _lines = null;
        _words = null;
    }
}
