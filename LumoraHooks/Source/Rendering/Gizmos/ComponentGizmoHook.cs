// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components.Gizmos;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks.Gizmos;

#nullable enable

[ImplementableHook(typeof(ComponentGizmo))]
public sealed class ComponentGizmoHook : ComponentHook<ComponentGizmo>
{
    private StandardMaterial3D? _material;
    private MeshInstance3D? _instance;
    private ImmediateMesh? _mesh;
    private Node3D? _parent;
    private int _drawnVersion = -1;

    public override void Initialize()
    {
        base.Initialize();

        _material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            // no depth test, a collider wireframe hidden by the mesh it wraps is useless
            NoDepthTest = true,
            AlbedoColor = new Color(1f, 1f, 1f, 1f),
        };
        UpdateVisuals();
    }

    public override void ApplyChanges()
    {
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        EnsureMesh();
        if (_instance == null || !GodotObject.IsInstanceValid(_instance))
            return;

        if (_drawnVersion != Owner.WireVersion)
        {
            _drawnVersion = Owner.WireVersion;
            DrawWire();
        }
        _instance.Visible = Owner.IsVisible;
    }

    // ShapeRoot is made with the gizmo, so its node is the parent of this one. reparent if the slot got rebuilt
    private void EnsureMesh()
    {
        var parent = Owner.ShapeRoot?.GetGeneratedNode3D(forceGenerate: true);
        if (parent == null || !GodotObject.IsInstanceValid(parent))
            return;

        if (_instance != null && GodotObject.IsInstanceValid(_instance) && ReferenceEquals(_parent, parent))
            return;

        if (_instance != null && GodotObject.IsInstanceValid(_instance))
            _instance.QueueFree();

        _mesh ??= new ImmediateMesh();
        _instance = new MeshInstance3D
        {
            Name = "GizmoWire",
            Mesh = _mesh,
            MaterialOverride = _material,
            // editor lines never cast, receive or occlude
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _parent = parent;
        parent.AddChild(_instance);
        _drawnVersion = -1;
    }

    private void DrawWire()
    {
        if (_mesh == null || _material == null)
            return;

        _mesh.ClearSurfaces();

        var vertices = Owner.WireVertices;
        var colors = Owner.WireColors;
        // builder only appends pairs but round down anyway, a surface begun and never closed fucks the mesh
        int count = vertices.Count & ~1;
        if (count == 0)
            return;

        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, _material);
        for (int i = 0; i < count; i++)
        {
            var c = colors.Count > i ? colors[i] : default;
            _mesh.SurfaceSetColor(new Color(c.r, c.g, c.b, c.a));
            var v = vertices[i];
            _mesh.SurfaceAddVertex(new Vector3(v.x, v.y, v.z));
        }
        _mesh.SurfaceEnd();
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld)
        {
            if (_instance != null && GodotObject.IsInstanceValid(_instance))
                _instance.QueueFree();
            _material?.Dispose();
            _mesh?.Dispose();
        }

        _instance = null;
        _parent = null;
        _material = null;
        _mesh = null;

        base.Destroy(destroyingWorld);
    }
}
