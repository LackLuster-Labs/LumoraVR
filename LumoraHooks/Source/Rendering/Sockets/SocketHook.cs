// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components.Sockets;

namespace Lumora.Godot.Hooks;

// the opt-in marker, a ring at the entrance, a short tick out the front and a line down to the depth. drawn on this
// machine only, through walls so you can find a socket inside a body - xlinka
[ImplementableHook(typeof(Socket))]
public sealed class SocketHook : ComponentHook<Socket>
{
    private const int Segments = 32;
    private const float DefaultRadius = 0.03f;
    private const float DefaultDepth = 0.1f;

    private MeshInstance3D? _marker;
    private ImmediateMesh? _mesh;
    private StandardMaterial3D? _material;
    private (bool Show, SocketKind Kind, float Depth, float Radius, bool Active) _drawn;

    public static IHook<Socket> Constructor() => new SocketHook();

    public override void Initialize()
    {
        base.Initialize();
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        var owner = Owner;
        if (owner == null || owner.IsDestroyed)
            return;
        bool show = owner.ShowMarker.Value && owner.Enabled.Value;
        float radius = owner.PlugWidth.Value > 1e-4f ? owner.PlugWidth.Value * 0.5f : DefaultRadius;
        var state = (Show: show, Kind: owner.Kind.Value, Depth: owner.ChannelDepth.Value, Radius: radius, Active: owner.Active.Value);
        if (state == _drawn && (_marker != null || !show))
            return;
        _drawn = state;
        if (!show)
        {
            if (_marker != null)
                _marker.Visible = false;
            return;
        }
        Ensure();
        Draw(state.Kind, state.Depth > 1e-4f ? state.Depth : DefaultDepth, radius, state.Active);
        _marker!.Visible = true;
    }

    private void Ensure()
    {
        if (_marker != null && GodotObject.IsInstanceValid(_marker))
            return;
        _mesh = new ImmediateMesh();
        _material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _marker = new MeshInstance3D
        {
            Name = "SocketMarker",
            Mesh = _mesh,
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        attachedNode.AddChild(_marker);
    }

    private void Draw(SocketKind kind, float depth, float radius, bool active)
    {
        var mesh = _mesh!;
        mesh.ClearSurfaces();
        var colour = kind switch
        {
            SocketKind.Hole => new Color(1f, 0.62f, 0.25f),
            SocketKind.Ring => new Color(0.3f, 0.82f, 1f),
            _ => new Color(0.66f, 0.55f, 1f),
        };
        colour.A = active ? 0.95f : 0.35f;
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        for (int i = 0; i < Segments; i++)
        {
            float a = Mathf.Tau * i / Segments, b = Mathf.Tau * (i + 1) / Segments;
            mesh.SurfaceSetColor(colour);
            mesh.SurfaceAddVertex(new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f));
            mesh.SurfaceSetColor(colour);
            mesh.SurfaceAddVertex(new Vector3(Mathf.Cos(b) * radius, Mathf.Sin(b) * radius, 0f));
        }
        mesh.SurfaceSetColor(colour);
        mesh.SurfaceAddVertex(Vector3.Zero);
        mesh.SurfaceSetColor(colour);
        mesh.SurfaceAddVertex(new Vector3(0f, 0f, radius * 1.5f));
        var inside = new Color(colour.R, colour.G, colour.B, colour.A * 0.6f);
        mesh.SurfaceSetColor(inside);
        mesh.SurfaceAddVertex(Vector3.Zero);
        mesh.SurfaceSetColor(inside);
        mesh.SurfaceAddVertex(new Vector3(0f, 0f, -depth));
        mesh.SurfaceEnd();
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (_marker != null && GodotObject.IsInstanceValid(_marker))
            _marker.QueueFree();
        _marker = null;
        _mesh = null;
        _material = null;
        base.Destroy(destroyingWorld);
    }
}
