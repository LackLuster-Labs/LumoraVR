// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

// move the carrier with the solved body or unbound props and extra armatures stay stuck at the bloody avatar root - xlinka
internal sealed class BodyCarrier
{
    private Slot? _carrier;
    private Slot? _body;
    private float3 _restPosition;
    private floatQ _restRotation = floatQ.Identity;
    private bool _moved;

    private bool IsBound => _carrier is { IsDestroyed: false } && _body is { IsDestroyed: false };

    // the avatar root's child that holds the body, never the body itself. its rest is how it sits now, the caller
    // puts it back with Rest first
    public void Bind(Slot? avatar, Slot? body)
    {
        Rest();
        _carrier = null;
        _body = null;
        if (avatar == null || body == null || avatar.IsDestroyed || body.IsDestroyed)
            return;
        var top = body;
        while (top.Parent != null && !ReferenceEquals(top.Parent, avatar))
            top = top.Parent;
        if (top.Parent == null || ReferenceEquals(top, body))
            return;
        _carrier = top;
        _body = body;
        _restPosition = top.LocalPosition.Value;
        _restRotation = top.LocalRotation.Value.Normalized;
    }

    // back at rest before anything reads the rest pose, and when the avatar comes off
    public void Rest()
    {
        if (!_moved)
            return;
        _moved = false;
        if (_carrier is not { IsDestroyed: false } carrier)
            return;
        if (!carrier.LocalPosition.IsDriven)
            carrier.LocalPosition.SetValueSilently(_restPosition, change: true);
        if (!carrier.LocalRotation.IsDriven)
            carrier.LocalRotation.SetValueSilently(_restRotation, change: true);
    }

    // after the solve, the rest root turned about pivot and slid by shift, the same move the rest body got
    public void Carry(in float3 pivot, in float3 shift, in floatQ turn)
    {
        if (!IsBound)
            return;
        var carrier = _carrier!;
        var body = _body!;
        var parent = carrier.Parent;
        var bodyParent = body.Parent;
        if (parent == null || bodyParent == null || carrier.LocalPosition.IsDriven || carrier.LocalRotation.IsDriven
            || body.LocalPosition.IsDriven || body.LocalRotation.IsDriven)
            return;

        float3 bodyPosition = body.GlobalPosition;
        floatQ bodyRotation = body.GlobalRotation;
        float3 rest = parent.LocalPointToGlobal(_restPosition);
        floatQ restRotation = parent.LocalRotationToGlobal(_restRotation);
        float3 placed = pivot + shift + turn * (rest - pivot);
        floatQ placedRotation = (turn * restRotation).Normalized;

        carrier.LocalPosition.SetValueSilently(parent.GlobalPointToLocal(placed), change: true);
        carrier.LocalRotation.SetValueSilently(parent.GlobalRotationToLocal(placedRotation).Normalized, change: true);
        _moved = true;

        // the body stays exactly where the solve put it, bodyParent sits under the carrier
        body.LocalPosition.SetValueSilently(bodyParent.GlobalPointToLocal(bodyPosition), change: true);
        body.LocalRotation.SetValueSilently(bodyParent.GlobalRotationToLocal(bodyRotation).Normalized, change: true);
    }
}
