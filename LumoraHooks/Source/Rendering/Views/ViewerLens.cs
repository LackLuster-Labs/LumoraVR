// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core.Components.Avatar;

namespace Lumora.Godot.Helpers;

// Measure the furthest eye-corner angle from head forward and the tangent of half-height using XR projections and poses; Camera3D.Fov is only a default in XR. - xlinka
// Non-XR perspective views use their camera frustum. Main thread. - xlinka
internal static class ViewerLens
{
    private const ulong RefreshFrames = 15;
    private static readonly StringName Head = "head";
    private static ulong _at = ulong.MaxValue;
    private static bool _watching;

    // radians
    public static float HalfAngle { get; private set; } = AvatarViewLod.ViewHalfAngle;

    public static float TanHalfHeight { get; private set; } = MathF.Tan(37.5f * MathF.PI / 180f);

    public static void Watch()
    {
        if (_watching || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _watching = true;
        tree.ProcessFrame += () => Refresh(false);
        Refresh(true);
    }

    public static void Refresh(bool now)
    {
        ulong frame = global::Godot.Engine.GetProcessFrames();
        if (!now && _at != ulong.MaxValue && frame >= _at && frame - _at < RefreshFrames)
            return;
        _at = frame;
        var camera = RenderHelper.ViewerCamera?.Invoke();
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            camera = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root?.GetCamera3D();
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            return;
        float half = 0f, tanHalfHeight = 0f;
        if (!Measure(camera, ref half, ref tanHalfHeight))
            return;
        HalfAngle = half;
        TanHalfHeight = tanHalfHeight;
        AvatarViewLod.ViewHalfAngle = half;
    }

    private static bool Measure(Camera3D camera, ref float half, ref float tanHalfHeight)
    {
        var xr = XRServer.PrimaryInterface;
        if (camera is XRCamera3D && xr != null && xr.IsInitialized() && camera.GetViewport() is { UseXR: true })
        {
            var size = xr.GetRenderTargetSize();
            double aspect = size.Y > 0f ? size.X / size.Y : 1.0;
            var projections = XRServer.GetCameraProjections(Head, aspect, camera.Near, camera.Far);
            // eye poses against the head, canted panels turn each eye outward
            var offsets = XRServer.GetCameraOffsets(Head);
            for (int v = 0; v < projections.Count; v++)
            {
                var eye = v < offsets.Count ? offsets[v].Basis.Orthonormalized() : Basis.Identity;
                Widest(projections[v], eye, ref half, ref tanHalfHeight);
            }
            return half > 0f && float.IsFinite(half);
        }
        if (camera.Projection != Camera3D.ProjectionType.Perspective)
            return false;
        Widest(camera.GetCameraProjection(), Basis.Identity, ref half, ref tanHalfHeight);
        return half > 0f && float.IsFinite(half);
    }

    public static void Widest(in Projection projection, in Basis eye, ref float half, ref float tanHalfHeight)
    {
        float xx = projection.X.X, yy = projection.Y.Y;
        if (!(MathF.Abs(xx) > 1e-6f) || !(MathF.Abs(yy) > 1e-6f) || !float.IsFinite(xx) || !float.IsFinite(yy))
            return;
        float right = (projection.Z.X + 1f) / xx, left = (projection.Z.X - 1f) / xx;
        float up = (projection.Z.Y + 1f) / yy, down = (projection.Z.Y - 1f) / yy;
        tanHalfHeight = MathF.Max(tanHalfHeight, 1f / MathF.Abs(yy));
        for (int i = 0; i < 4; i++)
        {
            var corner = eye * new Vector3((i & 1) == 0 ? left : right, (i & 2) == 0 ? down : up, -1f);
            float angle = corner.AngleTo(Vector3.Forward);
            if (float.IsFinite(angle))
                half = MathF.Max(half, angle);
        }
    }
}
