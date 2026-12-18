// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public class DashSurfacePortal : Component, ILaserPointerTarget, ILaserAxisTarget, ITouchSurface
{
    private UserspaceDashboard? _dash;

    public int InteractionTargetPriority => 1000;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        return new InteractionDescription
        {
            Name = Dash()?.HoveredTip(laser) ?? "Dashboard",
            Cursor = LaserCursor.Default,
        };
    }

    public bool TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, float maxDistance, out LaserPointerHit hit)
    {
        hit = default;
        if (!TryProject(rayOrigin, rayDirection, out var local, out var world))
            return false;

        var size = SurfaceSize();
        if (MathF.Abs(local.x) > size.x * 0.5f || MathF.Abs(local.y) > size.y * 0.5f)
            return false;

        float distance = (world - rayOrigin).Length;
        if (distance > maxDistance)
            return false;

        hit = new LaserPointerHit(distance, world);
        return true;
    }

    public void UpdateLaserPointer(InteractionBeam laser, int pointerId, in float3 rayOrigin, in float3 rayDirection, bool isPressed)
    {
        var dash = Dash();
        if (dash == null)
            return;

        if (!TryProject(rayOrigin, rayDirection, out var local, out var world))
        {
            dash.ClearVrPointer(laser, pointerId);
            return;
        }

        var size = SurfaceSize();
        float u = local.x / size.x + 0.5f;
        float v = 0.5f - local.y / size.y;
        dash.UpdateVrPointer(laser, pointerId, new float2(u, v), isPressed, (world - rayOrigin).Length);
    }

    public void ClearLaserPointer(InteractionBeam laser, int pointerId)
    {
        Dash()?.ClearVrPointer(laser, pointerId);
    }

    public bool TryGetLaserDragPoint(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, out float3 point)
        => TryProject(rayOrigin, rayDirection, out _, out point);

    // headset only, on a monitor the window wheel feed already reaches the dash and this would scroll every notch twice
    public bool ProcessLaserAxis(InteractionBeam laser, int pointerId, in float2 axis)
        => InHeadset && Dash()?.ProcessVrAxis(laser, pointerId, axis) == true;

    // monitor too, middle-button scroll drives the list directly and skips the wheel feed
    public Helio.UI.ScrollRect? ScrollUnderLaser(InteractionBeam laser, int pointerId)
        => Dash()?.ScrollUnderVrPointer(laser, pointerId);

    private static bool InHeadset => Engine.Current?.InputInterface?.IsVRActive == true;

    public bool DrawnOverView => Dash()?.DrawnOverView == true;

    // laser grab/release on the surface, forwarded to the dash canvas under the hover's pointer id
    // lifts a widget off a grid or drops a carried one onto it
    public IGrabbable? TryGrab(InteractionBeam laser)
        => Dash()?.TryGrabVrPointer(laser, laser.PointerId);

    public bool TryReceive(IReadOnlyList<IGrabbable> items, InteractionBeam laser)
        => Dash()?.TryReceiveVrPointer(laser, laser.PointerId, items) == true;

    // fingertip on the surface goes to the dash canvas like the laser, unrolled hit coord / surface size = canvas u/v
    // the dash canvas is a render target, a poke can't reach it directly -xlinka
    public bool AcceptsPhysicalTouch => true;

    public bool TryTouchProject(in float3 rayOrigin, in float3 rayDirection, float rayLength, out TouchSurfaceHit hit)
    {
        hit = default;
        if (Slot == null || !Slot.IsActive)
            return false;
        float dirLength = rayDirection.Length;
        if (dirLength <= 0.000001f)
            return false;
        var direction = rayDirection / dirLength;
        if (!TryProject(rayOrigin, direction, out var local, out var world))
            return false;

        var size = SurfaceSize();
        if (MathF.Abs(local.x) > size.x * 0.5f || MathF.Abs(local.y) > size.y * 0.5f)
            return false;

        float distance = (world - rayOrigin).Length;
        if (distance > rayLength)
            return false;

        float3 normal = Slot.Forward;
        float normalLength = normal.Length;
        normal = normalLength > 0.000001f ? normal / normalLength : float3.Forward;
        hit = new TouchSurfaceHit(distance, world, normal, local);
        return true;
    }

    public void UpdateTouchPointer(int pointerId, in TouchSurfaceHit hit, bool pressed, User? actor)
    {
        var dash = Dash();
        if (dash == null)
            return;
        var size = SurfaceSize();
        float u = hit.Local.x / size.x + 0.5f;
        float v = 0.5f - hit.Local.y / size.y;
        dash.UpdateTouchPointer(pointerId, new float2(u, v), pressed);
    }

    public void ClearTouchPointer(int pointerId, User? actor)
    {
        Dash()?.ClearTouchPointer(pointerId);
    }

    private UserspaceDashboard? Dash() => _dash ??= Slot.GetComponentInParents<UserspaceDashboard>();

    private float2 SurfaceSize()
    {
        var mesh = Slot.GetComponent<CurvedPlaneMesh>();
        return mesh != null ? mesh.Size.Value : new float2(1f, 0.5625f);
    }

    private bool TryProject(in float3 origin, in float3 direction, out float2 local, out float3 world)
    {
        local = default;
        world = default;

        // on a monitor the plane is fitted to the lens, make it this ray's lens first - xlinka
        Dash()?.MatchDesktopLens();
        var localOrigin = Slot.GlobalPointToLocal(origin);
        var localDir = Slot.GlobalDirectionToLocal(direction.Normalized);

        var mesh = Slot.GetComponent<CurvedPlaneMesh>();
        if (!CurvedPlaneRay.TryHit(SurfaceSize(), mesh?.Curvature.Value ?? 0f, localOrigin, localDir, out local, out var point))
            return false;
        world = Slot.LocalPointToGlobal(point);
        return true;
    }
}
