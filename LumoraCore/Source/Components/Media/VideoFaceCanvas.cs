// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// covers the whole picture, but tools, the colour picker and user graphs still have to hit the screen behind it - xlinka
[ComponentCategory("Hidden")]
public sealed class VideoFaceCanvas : Canvas, ILaserPointerTarget, ITouchSurface
{
    internal Button? Picture;

    // asked once when a press starts, false ignores that press until release
    internal Func<IUIPointerTarget?, bool>? MayPress;

    // a user graph or component listens to the screen, beams pass through the bare picture
    internal bool OpenToAll;

    internal double TouchedAt { get; private set; } = double.NegativeInfinity;

    private readonly HashSet<int> _down = new();
    private readonly HashSet<int> _muted = new();

    private bool Passes(InteractionBeam laser)
    {
        if (OpenToAll || ColorPickerPanel.ActiveSampler is { IsDestroyed: false, IsSampling: true })
            return true;
        var hand = laser.Slot?.GetComponentInParent<HandTool>(includeSelf: true);
        return hand?.ActiveToolItem.Target is { IsDestroyed: false } tool && tool.Enabled.Value;
    }

    bool ILaserPointerTarget.TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection,
        float maxDistance, out LaserPointerHit hit)
    {
        if (!TryGetLaserPointerHit(laser, in rayOrigin, in rayDirection, maxDistance, out hit))
            return false;
        if (Picture == null || !Passes(laser))
            return true;
        return !TryHitTest(rayOrigin, rayDirection, out var under) || !ReferenceEquals(under.Interactable, Picture);
    }

    void ILaserPointerTarget.UpdateLaserPointer(InteractionBeam laser, int pointerId, in float3 rayOrigin, in float3 rayDirection, bool isPressed)
        => UpdateLaserPointer(laser, pointerId, in rayOrigin, in rayDirection, Lets(pointerId, isPressed, in rayOrigin, in rayDirection));

    void ITouchSurface.UpdateTouchPointer(int pointerId, in TouchSurfaceHit hit, bool pressed, User? actor)
    {
        TouchedAt = World?.Time.TotalTime ?? 0.0;
        UpdateTouchPointer(pointerId, in hit, Lets(pointerId, pressed, hit.Point + hit.Normal * CanvasTouchSource.PointerLift, -hit.Normal), actor);
    }

    private bool Lets(int pointerId, bool pressed, in float3 rayOrigin, in float3 rayDirection)
    {
        if (!pressed)
        {
            _down.Remove(pointerId);
            _muted.Remove(pointerId);
            return false;
        }
        if (_down.Add(pointerId) && MayPress != null
            && !MayPress(TryHitTest(rayOrigin, rayDirection, out var under) ? under.Interactable : null))
            _muted.Add(pointerId);
        return !_muted.Contains(pointerId);
    }
}
