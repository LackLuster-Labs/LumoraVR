// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Utility;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// spawn distances use user-scale metres and the readable face is +Z - xlinka
internal static class InspectorSpawnPose
{
    // metres out in a headset or third person, file dialogs sit a bit nearer -xlinka
    public const float PanelDistance = 0.7f;
    public const float BrowserDistance = 0.6f;

    // metres down the cursor ray where first person works, the desktop menu opens there and so does everything else -xlinka
    public const float WorkingDistance = 0.5f;

    // the free camera puts nodes and panels alike a metre off its lens -xlinka
    public const float FreeCamDistance = 1f;

    // the sight line starts out past the face and whatever is held up to it, stops a share of itself short of a
    // surface and looks a bit past the spot. a panel flush on a wall z-fights the bloody thing -xlinka
    private const float SightStart = 0.2f;
    private const float StandOff = 0.05f;
    private const float LookPast = 1.1f;

    // the local user's size in that world, one when there is nobody or it has gone to nothing
    public static float UserScale(World world)
    {
        float scale = world.LocalUser?.Root?.GlobalScale ?? 1f;
        return float.IsFinite(scale) && scale > 1e-4f ? scale : 1f;
    }

    public static floatQ PersonFrame(World world)
    {
        var root = world.LocalUser?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed)
            return floatQ.Identity;
        var frame = root.ActiveRootOverride ?? root.TrackingSpaceSlot;
        return frame != null && !frame.IsDestroyed ? frame.GlobalRotation : floatQ.Identity;
    }

    // rotate about user up with +Z facing the eyes - xlinka
    public static floatQ Facing(World world, float3 at, floatQ fallback)
    {
        var head = world.LocalUser?.Root?.HeadSlot;
        if (head == null || head.IsDestroyed)
            return fallback;
        var person = PersonFrame(world);
        var toViewer = person.Inverse * (head.GlobalPosition - at);
        toViewer.y = 0f;
        if (toViewer.LengthSquared <= 1e-8f)
            return fallback;
        return (person * floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toViewer.x, toViewer.z))).Normalized;
    }

    // a monitors sight line, the cameras ray through the free cursor while the window has focus, else through the
    // middle of the view. view is the cameras turn. first person puts the ray back on the head as it is now, the
    // cursor got projected off the camera as it was last drawn. false in a headset or with no head -xlinka
    public static bool TryDesktopRay(World world, out float3 origin, out float3 direction, out floatQ view)
    {
        origin = default;
        direction = float3.Backward;
        view = floatQ.Identity;
        var input = Engine.Current?.InputInterface;
        var head = world?.LocalUser?.Root?.HeadSlot;
        if (input == null || input.IsVRActive || head == null || head.IsDestroyed)
            return false;
        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        bool camera = input.DesktopCameraPoseValid && (focused == null || ReferenceEquals(focused, world));
        if (camera && input.IsWindowFocused && (input.CursorFree || input.IsDashboardOpen) && input.DesktopCursorRayValid)
        {
            origin = input.DesktopCursorRayOrigin;
            direction = input.DesktopCursorRayDirection;
        }
        else if (!camera || !input.TryGetDesktopViewRay(float2.Zero, out origin, out direction))
        {
            view = head.GlobalRotation;
            origin = head.GlobalPosition;
            direction = view * float3.Backward;
            return true;
        }
        view = input.DesktopCameraRotation;
        if (!CameraOffHead(input))
        {
            var fromCamera = view.Inverse;
            view = head.GlobalRotation;
            origin = head.GlobalPosition + view * (fromCamera * (origin - input.DesktopCameraPosition));
            direction = view * (fromCamera * direction);
        }
        float length = direction.Length;
        direction = length > 1e-6f ? direction / length : view * float3.Backward;
        return true;
    }

    // desktop placement uses the cursor ray or focused panel plane in user-scale metres
    // third-person placement must use the avatar rather than the distant camera - xlinka
    public static bool TryScreenPoint(World world, out float3 point, out floatQ view)
    {
        point = default;
        if (!TryDesktopRay(world, out var origin, out var direction, out view) || ThirdPerson(world))
            return false;
        var input = Engine.Current?.InputInterface;
        if (input is { DesktopViewOnPanel: true, DesktopViewPanelDistance: > 0f })
        {
            var normal = input.DesktopCameraRotation * float3.Backward;
            var plane = input.DesktopCameraPosition + normal * input.DesktopViewPanelDistance;
            float facing = float3.Dot(direction, normal);
            if (facing > 1e-4f)
            {
                point = origin + direction * (float3.Dot(plane - origin, normal) / facing);
                return true;
            }
        }
        float metres = FreeCam() ? FreeCamDistance : WorkingDistance;
        point = origin + direction * (metres * UserScale(world));
        return true;
    }

    // third person on a monitor, panels go in front of the avatars head down the cameras look and nodes at the tool
    // tip the desktop hand reaches toward the cursor -xlinka
    public static bool ThirdPerson(World world)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.DesktopExternalCameraAim || FreeCam() || input.DesktopViewOnPanel)
            return false;
        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        return focused == null || ReferenceEquals(focused, world);
    }

    // desktop screen placement bypasses obstruction checks; otherwise +Z faces back along the view or along a blocking surface's normal
    // exclude placing from obstruction checks and return false without a head - xlinka
    public static bool TryInFront(World world, float metres, out float3 position, out floatQ rotation, Slot? placing = null)
    {
        position = default;
        rotation = floatQ.Identity;
        var root = world?.LocalUser?.Root;
        var head = root?.HeadSlot;
        if (world == null || root == null || root.Slot == null || head == null || head.IsDestroyed)
            return false;
        if (TryScreenPoint(world, out position, out rotation))
            return true;
        var up = PersonFrame(world) * float3.Up;
        var view = ThirdPerson(world) ? Engine.Current?.InputInterface?.DesktopCameraRotation ?? head.GlobalRotation : head.GlobalRotation;
        var eye = head.GlobalPosition;
        var look = view * float3.Backward;
        float size = UserScale(world);
        var target = eye + look * (metres * size);
        var from = eye + look * (SightStart * size);
        var line = target - from;
        float along = line.Length;
        if (along > 1e-5f && SurfaceInTheWay(world, root.Slot, placing, from, line / along, along * LookPast, out var hit, out var normal))
        {
            var direction = line / along;
            position = hit - direction * (along * StandOff);
            rotation = FacingAlong(position, normal, up, view);
            return true;
        }
        position = target;
        rotation = FacingAlong(position, -look, up, view);
        return true;
    }

    // no head keeps where it is and only takes the size -xlinka
    public static void PlaceInFront(Slot panel, World world, float panelScale, float metres = PanelDistance)
    {
        if (TryInFront(world, metres, out var position, out var rotation, panel))
        {
            panel.GlobalPosition = position;
            panel.GlobalRotation = rotation;
        }
        SetScale(panel, world, panelScale);
    }

    public static void PlaceAt(Slot panel, World world, float3 position, floatQ fallback, float panelScale)
    {
        panel.GlobalPosition = position;
        panel.GlobalRotation = Facing(world, position, fallback);
        SetScale(panel, world, panelScale);
    }

    public static void SetScale(Slot panel, World world, float panelScale)
        => panel.GlobalScale = float3.One * (panelScale * UserScale(world));

    // third person and the free camera look from somewhere that isnt the head -xlinka
    private static bool CameraOffHead(InputInterface input) => input.DesktopExternalCameraAim || FreeCam();

    // the camera controller flags free cam on the input and on the focused user, whichever got set first counts -xlinka
    private static bool FreeCam() => UserInputState.FocusedFreeCamActive || Engine.Current?.InputInterface?.DesktopFreeCamera == true;

    // +Z looking along front, pitch and all
    public static floatQ FacingAlong(float3 at, float3 front, float3 up, floatQ fallback)
        => UserFacing.TryLookRotation(at, at + front, up, yawOnly: false, out var rotation) ? rotation : fallback;

    // test panel and card surfaces separately because their trigger grab volumes are absent from solid casts - xlinka
    private static bool SurfaceInTheWay(World world, Slot person, Slot? placing, float3 from, float3 direction, float reach,
        out float3 point, out float3 normal)
    {
        point = default;
        normal = -direction;
        float nearest = reach;
        bool found = false;
        var skip = new List<Slot>(2) { person };
        if (placing != null)
            skip.Add(placing);
        if (world.Physics is { } physics && physics.Raycast(in from, in direction, reach, skip, out var hit) && hit.Distance <= nearest)
        {
            nearest = hit.Distance;
            point = hit.Point;
            normal = hit.Normal;
            found = true;
        }
        foreach (var target in world.LiveInteractionTargets())
        {
            if (target is not Canvas { IsDestroyed: false } canvas || !canvas.Enabled.Value || canvas.Slot is not { IsActive: true } slot)
                continue;
            if (Within(slot, person) || (placing != null && Within(slot, placing)))
                continue;
            if (slot.GetComponentInParents<PanelShell>() == null && slot.GetComponentInParents<ScriptGraphNode>() == null)
                continue;
            if (!canvas.TryResolveUISlot(from, direction, out _, out var at))
                continue;
            float distance = float3.Dot(at - from, direction);
            if (distance < 0f || distance >= nearest)
                continue;
            nearest = distance;
            point = at;
            normal = slot.GlobalRotation * float3.Forward;
            found = true;
        }
        if (found && float3.Dot(normal, direction) > 0f)
            normal = -normal;
        if (found && normal.LengthSquared > 1e-8f)
            normal = normal.Normalized;
        else if (found)
            normal = -direction;
        return found;
    }

    private static bool Within(Slot slot, Slot under) => ReferenceEquals(slot, under) || slot.IsDescendantOf(under);
}
