// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class DashWindowBar : InteractionElement, IUIGrabbable
{
    // angles at beam distance, valid at any reach = drag start past the squeeze jolt, rest drift, rest time
    private const float DragAngle = 1.5f * MathF.PI / 180f;
    private const float RestAngle = 0.75f * MathF.PI / 180f;
    private const double RestSeconds = 0.1;

    internal DashWindow? Window;

    private float2 _pressPoint;
    private float2 _lastPoint;
    private float2 _startPosition;
    private bool _pressed;
    private bool _moving;
    private UIInteractionSource _pressSource;
    private int _pressPointer;
    // per hand = beam rest point on the bar, rest start, and start of the rest before it
    // the press squeeze can jolt the beam on the press frame, that jolt isnt a sweep
    private readonly float2[] _restPoint = new float2[2];
    private readonly double[] _restSince = new double[2];
    private readonly double[] _restBefore = new double[2];

    protected override void OnHoverEnter(in UIInteractionContext context) => TrackRest(in context, entered: true);

    protected override void OnHoverMove(in UIInteractionContext context) => TrackRest(in context, entered: false);

    protected override void OnPress(in UIInteractionContext context)
    {
        _pressed = false;
        _moving = false;
        var window = Window;
        if (window == null || window.IsDestroyed)
            return;
        _pressed = !SweptIn(in context);
        _pressSource = context.Source;
        _pressPointer = context.PointerId;
        _pressPoint = context.LocalPoint;
        _lastPoint = context.LocalPoint;
        _startPosition = window.Position;
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        var window = Window;
        if (!_pressed || context.Source != _pressSource || context.PointerId != _pressPointer
            || window == null || window.IsDestroyed || window.Workspace == null || window.Dashboard == null)
            return;
        _lastPoint = context.LocalPoint;
        if (!_moving)
        {
            if (!Travelled(in context, in _pressPoint))
                return;
            _moving = true;
        }
        var delta = context.LocalPoint - _pressPoint;
        window.Workspace.DragTo(window, new float2(_startPosition.x + delta.x, _startPosition.y - delta.y),
            window.Dashboard.TopDown(context.LocalPoint));
    }

    protected override void OnRelease(in UIInteractionContext context)
    {
        // another hands release doesnt end this drag. a canvas release-all has no source and does end it
        // a finger of the pressing hand taking over on its own pointer ends it too, drop at the beams last position
        bool own = context.Source == _pressSource && context.PointerId == _pressPointer;
        bool takenOver = context.Source == UIInteractionSource.Touch && HandOf(_pressSource) >= 0
            && HandOf(_pressSource) == HandOf(CanvasTouchSource.SideOf(context.PointerId));
        if (_pressed && context.Source != UIInteractionSource.Unknown && !own && !takenOver)
            return;
        var window = Window;
        bool moving = _pressed && _moving;
        _pressed = false;
        _moving = false;
        if (!moving || window == null || window.IsDestroyed || window.Workspace == null || window.Dashboard == null)
            return;
        var end = own ? EndPoint(in context, in _lastPoint) : _lastPoint;
        window.Workspace.EndDrag(window, window.Dashboard.TopDown(end));
    }

    public IGrabbable? TryGrab(in UIInteractionContext context)
    {
        var window = Window;
        if (window == null || window.IsDestroyed || window.Workspace == null)
            return null;
        return window.Workspace.GrabOut(window);
    }

    internal static bool Travelled(in UIInteractionContext context, in float2 pressPoint)
    {
        float slop = DragPassThreshold;
        if (FromHeadset(in context))
            slop = MathF.Max(slop, Margin(in context, DragAngle));
        return (context.LocalPoint - pressPoint).LengthSquared > slop * slop;
    }

    // a press cut short, beam off the dash or dash closed, can release with no ray and a point at the canvas middle
    // then it ends at the last seen pointer position
    internal static float2 EndPoint(in UIInteractionContext context, in float2 lastSeen)
        => context.RayDirection == float3.Zero ? lastSeen : context.LocalPoint;

    private void TrackRest(in UIInteractionContext context, bool entered)
    {
        int hand = HandOf(context.Source);
        if (hand < 0)
            return;
        float reach = Margin(in context, RestAngle);
        if (entered || (context.LocalPoint - _restPoint[hand]).LengthSquared > reach * reach)
        {
            double now = World?.Time.TotalTime ?? 0.0;
            _restBefore[hand] = entered ? now : _restSince[hand];
            _restPoint[hand] = context.LocalPoint;
            _restSince[hand] = now;
        }
    }

    private bool SweptIn(in UIInteractionContext context)
    {
        int hand = HandOf(context.Source);
        if (hand < 0 || !FromHeadset(in context))
            return false;
        double now = World?.Time.TotalTime ?? 0.0;
        double since = _restSince[hand] >= now ? _restBefore[hand] : _restSince[hand];
        return now - since < RestSeconds;
    }

    // the desktop mouse is a laser too, only a worn headset gets the angular rules
    private static bool FromHeadset(in UIInteractionContext context)
    {
        if (context.Source is not (UIInteractionSource.VRLeft or UIInteractionSource.VRRight))
            return false;
        var input = Engine.Current?.InputInterface;
        return input == null || input.IsVRActive;
    }

    // angle at beam distance, in this canvas's units
    private static float Margin(in UIInteractionContext context, float angle)
    {
        float scale = MathF.Abs(context.Canvas?.Slot?.GlobalScale.x ?? 0f);
        return scale > 0.000001f ? context.Distance * angle / scale : 0f;
    }

    private static int HandOf(UIInteractionSource source) => source switch
    {
        UIInteractionSource.VRLeft => 0,
        UIInteractionSource.VRRight => 1,
        _ => -1,
    };

    private static int HandOf(Chirality side) => side switch
    {
        Chirality.Left => 0,
        Chirality.Right => 1,
        _ => -1,
    };
}
