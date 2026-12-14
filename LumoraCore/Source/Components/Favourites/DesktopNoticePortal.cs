// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DesktopNoticePortal : Component, ILaserPointerTarget
{
    private const float HitDistance = 0.04f;

    private DesktopNotices? _notices;

    public int InteractionTargetPriority => 2000;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
        => new() { Cursor = LaserCursor.Default };

    public bool TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, float maxDistance, out LaserPointerHit hit)
    {
        hit = default;
        var notices = Notices();
        if (notices == null || !notices.TakesPointer || HitDistance > maxDistance)
            return false;
        if (!notices.TryCanvasPoint(rayDirection.Normalized, out var point) || !notices.Hits(point))
            return false;
        hit = new LaserPointerHit(HitDistance, rayOrigin + rayDirection.Normalized * HitDistance);
        return true;
    }

    public void UpdateLaserPointer(InteractionBeam laser, int pointerId, in float3 rayOrigin, in float3 rayDirection, bool isPressed)
    {
        var notices = Notices();
        if (notices == null)
            return;
        if (!notices.TakesPointer || !notices.TryCanvasPoint(rayDirection.Normalized, out var point))
        {
            notices.ClearPoint(pointerId);
            return;
        }
        notices.Point(pointerId, point, isPressed);
    }

    public void ClearLaserPointer(InteractionBeam laser, int pointerId) => Notices()?.ClearPoint(pointerId);

    private DesktopNotices? Notices()
    {
        if (_notices == null || _notices.IsDestroyed)
            _notices = Slot?.GetComponentInParents<DesktopNotices>();
        return _notices;
    }
}
