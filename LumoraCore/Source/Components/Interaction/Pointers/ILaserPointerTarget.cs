// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

public readonly struct LaserPointerHit
{
    public readonly float Distance;
    public readonly float3 Point;

    public LaserPointerHit(float distance, in float3 point)
    {
        Distance = distance;
        Point = point;
    }
}

public interface ILaserPointerTarget : IInteractionTarget
{
    bool TryGetLaserPointerHit(
        InteractionBeam laser,
        in float3 rayOrigin,
        in float3 rayDirection,
        float maxDistance,
        out LaserPointerHit hit);

    void UpdateLaserPointer(
        InteractionBeam laser,
        int pointerId,
        in float3 rayOrigin,
        in float3 rayDirection,
        bool isPressed);

    void ClearLaserPointer(InteractionBeam laser, int pointerId);

    // drag point for a held press while the ray is off the target, the point the drag reads on the surface extended
    // past its edge
    // false ends the beam on the ray at the press depth
    bool TryGetLaserDragPoint(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, out float3 point)
    {
        point = default;
        return false;
    }
}

public interface ILaserAxisTarget
{
    bool ProcessLaserAxis(InteractionBeam laser, int pointerId, in float2 axis);

    // for things that drive the scroll themselves (desktop middle-button scroll, DesktopAutoscroll). null when
    // nothing under the laser scrolls
    Helio.UI.ScrollRect? ScrollUnderLaser(InteractionBeam laser, int pointerId) => null;
}

public interface ILaserSecondaryTarget
{
    bool TriggerLaserSecondary(InteractionBeam laser, int pointerId);
}
