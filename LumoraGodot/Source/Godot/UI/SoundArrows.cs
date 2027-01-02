// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Audio;
using Lumora.Godot.Helpers;

namespace Lumora.Source.Godot.UI;

internal sealed class SoundArrows
{
    private readonly List<WorldAudioManager.SoundCue> _cues = new();
    private MeshInstance3D? _view;
    private ImmediateMesh? _mesh;

    public void Tick(Camera3D? camera, WorldAudioManager? audio)
    {
        if (!GodotObject.IsInstanceValid(camera) || audio == null ||
            (!EngineSettings.VoiceSoundArrows && !EngineSettings.WorldSoundArrows))
        {
            Hide();
            return;
        }

        audio.ReadSoundCues(_cues);
        if (_cues.Count == 0)
        {
            Hide();
            return;
        }

        var cam = camera!;
        bool vr = cam is XRCamera3D;
        var size = cam.GetViewport().GetVisibleRect().Size;
        float aspect = size.X / MathF.Max(1f, size.Y);
        float tangent = MathF.Tan(cam.Fov * MathF.PI / 360f);
        float halfY = vr ? 0.85f : cam.KeepAspect == Camera3D.KeepAspectEnum.Width ? tangent / aspect : tangent;
        float halfX = vr ? 0.85f : halfY * aspect;
        if (!(halfX > 0 && halfY > 0)) { Hide(); return; }

        // Merge nearby sources per category. Keep the two rings separate when directions coincide.
        uint occupied = 0;
        foreach (var cue in _cues)
        {
            var d = cue.Direction;
            if (d.z < 0 && MathF.Abs(d.x) <= -d.z * halfX && MathF.Abs(d.y) <= -d.z * halfY)
                continue;
            // Godot camera space looks along -Z. A level sound directly behind points down.
            var arrow = new Vector2(d.x, d.y - MathF.Max(0, d.z));
            if (arrow.LengthSquared() < 1e-8f) arrow = new Vector2(0, -1);
            arrow = arrow.Normalized();
            int sector = (int)MathF.Round(arrow.Angle() * 8f / MathF.PI) & 15;
            uint bit = 1u << (sector + (cue.Voice ? 16 : 0));
            if ((occupied & bit) != 0) continue;
            if (occupied == 0) Begin(cam);
            occupied |= bit;
            float radius = (vr ? 0.68f : 0.91f) - (cue.Voice ? 0f : 0.15f);
            float edge = MathF.Max(MathF.Abs(arrow.X) / halfX, MathF.Abs(arrow.Y) / halfY);
            var tip = arrow * (radius / edge);
            float width = MathF.Min(halfX, halfY) * (vr ? 0.046f : 0.036f);
            var ink = cue.Voice ? new Color(0.2f, 0.95f, 1f) : new Color(1f, 0.73f, 0.12f);
            Chevron(tip, arrow, width, ink);
            if (cue.Voice) Chevron(tip - arrow * width, arrow, width, ink);
        }
        if (occupied == 0) { Hide(); return; }
        _mesh!.SurfaceEnd();
        _view!.Visible = true;
    }

    private void Hide()
    {
        if (GodotObject.IsInstanceValid(_view) && _view!.Visible) _view.Visible = false;
    }

    private void Begin(Camera3D camera)
    {
        if (!GodotObject.IsInstanceValid(_view))
        {
            _mesh = new ImmediateMesh();
            _view = new MeshInstance3D
            {
                Name = "SoundArrows",
                Mesh = _mesh,
                Layers = RenderHelper.EYES_ONLY_LAYER,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                IgnoreOcclusionCulling = true,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    NoDepthTest = true,
                    DisableFog = true,
                    VertexColorUseAsAlbedo = true,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    RenderPriority = 127
                }
            };
            camera.AddChild(_view);
        }
        else if (_view!.GetParent() != camera) _view.Reparent(camera, false);
        _view!.Scale = Vector3.One * MathF.Max(camera.Near * 2f, 1.5f);
        _mesh!.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
    }

    private void Chevron(Vector2 tip, Vector2 axis, float width, Color color)
    {
        var side = new Vector2(-axis.Y, axis.X) * width;
        Stroke(tip + axis * (width * 0.18f), side * 1.17f, axis * width * 0.78f, Colors.Black);
        Stroke(tip, side, axis * width * 0.43f, color);

        void Stroke(Vector2 point, Vector2 wing, Vector2 thickness, Color ink)
        {
            _mesh!.SurfaceSetColor(ink);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var end = point + wing * sign - axis * width * 0.75f;
                Vertex(point); Vertex(end); Vertex(end - thickness);
                Vertex(point); Vertex(end - thickness); Vertex(point - thickness);
            }
        }
        void Vertex(Vector2 p) => _mesh!.SurfaceAddVertex(new Vector3(p.X, p.Y, -1f));
    }
}
