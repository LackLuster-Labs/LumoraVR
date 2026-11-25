// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// every peer computes facing locally, no sync generation, per-viewer divergence by design - xlinka
[ComponentCategory("Utility")]
public class FaceLocalUser : Component
{
    private sealed class ViewpointCache
    {
        public ulong Frame = ulong.MaxValue;
        public bool Valid;
        public float3 Point;
    }

    private static readonly ConditionalWeakTable<World, ViewpointCache> Viewpoints = new();

    // viewer moves under this leave the plates alone, at the closest reading distance it turns the facing less than
    // the write threshold below ignores anyway
    private const float ViewerMoveEpsilon = 0.001f;

    private ViewpointCache? _viewpoint;
    private bool _hasLast;
    private float3 _lastViewer;
    private float3 _lastPosition;
    private floatQ _lastParentRotation;
    private floatQ _lastLocal;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var slot = Slot;
        var parent = slot?.Parent;
        var world = World;
        if (slot == null || parent == null || world == null)
            return;

        var cache = _viewpoint ??= Viewpoints.GetValue(world, static _ => new ViewpointCache());
        ulong frame = world.Time.UpdateIndex;
        if (cache.Frame != frame)
        {
            cache.Frame = frame;
            cache.Valid = TryResolveViewpoint(world, out cache.Point);
        }
        if (!cache.Valid)
            return;

        var viewPoint = cache.Point;
        if (slot.ActiveUserRoot is { IsLocalUserRoot: true } own && !UserInputState.FocusedExternalCameraActive
            && own.HeadSlot is { IsDestroyed: false } head && slot.GetComponentInParents<Interaction.Grabber>() == null)
        {
            var ahead = head.GlobalRotation * new float3(0f, 0f, -1f);
            ahead.y = 0f;
            if (ahead.LengthSquared > 1e-6f)
                viewPoint = head.GlobalPosition + ahead.Normalized * own.GlobalScale;
        }
        var position = slot.GlobalPosition;
        var parentRotation = parent.GlobalRotation;
        var current = slot.LocalRotation.Value;
        if (_hasLast
            && float3.DistanceSquared(viewPoint, _lastViewer) < ViewerMoveEpsilon * ViewerMoveEpsilon
            && Same(in position, in _lastPosition)
            && Same(in parentRotation, in _lastParentRotation)
            && Same(in current, in _lastLocal))
        {
            return;
        }

        // yaw only, the readable front of quad/canvas content is +Z, point it at the viewer without tipping. shared
        // with FaceUser so both use the hand-built basis, floatQ.LookRotation returns the fucking inverse
        if (!Utility.UserFacing.TryLookRotation(position, viewPoint, float3.Up, yawOnly: true, out var global))
            return;

        var local = parentRotation.Inverse * global;

        float dot = floatQ.Dot(local, current);
        if (1f - (dot < 0 ? -dot : dot) > 1e-6f)
        {
            // per-viewer billboard of a possibly REMOTE nameplate. on an observer the writes actor is the observer
            // who doesnt own the plate, so its denied and the badge stops facing you. local-only visual with no
            // sync, bypass the gate -xlinka
            using var bypass = world.DataModelPermissions?.EnterSystemBypass();
            slot.LocalRotation.SetValueSilently(local, change: true);
            current = local;
        }

        _hasLast = true;
        _lastViewer = viewPoint;
        _lastPosition = position;
        _lastParentRotation = parentRotation;
        _lastLocal = current;
    }

    // viewpoint is the CAMERA not the head, in freecam or third person the head stays on the body while the camera
    // orbits and a billboard aimed at the head shows the camera its arse. head is the fallback for VR and first
    // person
    // where they match -xlinka
    private static bool TryResolveViewpoint(World world, out float3 point)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && world.Focus == World.WorldFocus.Focused && UserInputState.FocusedExternalCameraActive)
        {
            point = input.DesktopCameraPosition;
            return true;
        }

        var viewerHead = world.LocalUser?.Root?.HeadSlot;
        if (viewerHead == null || viewerHead.IsDestroyed)
        {
            point = default;
            return false;
        }
        point = viewerHead.GlobalPosition;
        return true;
    }

    private static bool Same(in float3 a, in float3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

    private static bool Same(in floatQ a, in floatQ b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;
}
