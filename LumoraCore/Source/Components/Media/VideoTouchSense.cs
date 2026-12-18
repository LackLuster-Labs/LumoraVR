// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// with the controls hidden there is no canvas for a fingertip, this only notes the touch so the player shows them. beams
// never hit it
[ComponentCategory("Hidden")]
public sealed class VideoTouchSense : Component, ILaserPointerTarget, ITouchSurface
{
    private VideoPlayer? _player;

    internal double TouchedAt { get; private set; } = double.NegativeInfinity;

    internal static VideoTouchSense Make(VideoPlayer player)
    {
        var slot = player.Slot.AddLocalSlot("Touch sense");
        slot.Persistent.Value = false;
        var sense = slot.AttachComponent<VideoTouchSense>();
        sense._player = player;
        return sense;
    }

    public int InteractionTargetPriority => 0;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser) => default;

    public bool TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, float maxDistance, out LaserPointerHit hit)
    {
        hit = default;
        return false;
    }

    public void UpdateLaserPointer(InteractionBeam laser, int pointerId, in float3 rayOrigin, in float3 rayDirection, bool isPressed) { }

    public void ClearLaserPointer(InteractionBeam laser, int pointerId) { }

    public bool AcceptsPhysicalTouch => _player is { IsDestroyed: false } player && player.Face is not { Slot.ActiveSelf.Value: true };

    public bool TryTouchProject(in float3 rayOrigin, in float3 rayDirection, float rayLength, out TouchSurfaceHit hit)
    {
        hit = default;
        if (Slot is not { IsActive: true } slot || _player == null)
            return false;
        var origin = slot.GlobalPointToLocal(rayOrigin);
        var direction = slot.GlobalDirectionToLocal(rayDirection);
        if (direction.z > -0.000001f)
            return false;
        float t = -origin.z / direction.z;
        if (t < 0f || t > rayLength)
            return false;
        var at = origin + direction * t;
        var half = _player.ShownSize * 0.5f;
        if (!(at.x >= -half.x && at.x <= half.x && at.y >= -half.y && at.y <= half.y))
            return false;
        hit = new TouchSurfaceHit(t, slot.LocalPointToGlobal(at), slot.Forward.Normalized, new float2(at.x, at.y));
        return true;
    }

    public void UpdateTouchPointer(int pointerId, in TouchSurfaceHit hit, bool pressed, User? actor)
        => TouchedAt = World?.Time.TotalTime ?? 0.0;

    public void ClearTouchPointer(int pointerId, User? actor) { }
}
