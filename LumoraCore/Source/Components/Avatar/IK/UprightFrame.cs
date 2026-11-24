// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Avatar;

// map the users root up to +Y for the solve then put the root back
// keep the body centre fixed or rotating the frame counts as bloody walking - xlinka
public sealed class UprightFrame
{
    private const float Level = 0.9999999f;
    private const float RoundingOnlySq = 1e-8f;
    private const double LetGoAfter = 1.0;   // s back on world up before the frame lets go

    private floatQ _turn = floatQ.Identity;
    private floatQ _back = floatQ.Identity;
    private float3 _shift = float3.Zero;
    private float3 _inFrame;
    private bool _held;
    private double _levelSince = double.NaN;
    private bool _inside;
    private int _depth;
    private Slot? _root;
    private float3 _savedPosition;
    private floatQ _savedRotation;
    private CharacterController? _character;
    private UserRoot? _person;

    public bool Inside => _inside;

    // pairs with Leave, a capture reached from inside a solve stays in the same frame
    public void Enter(Slot? root)
    {
        _depth++;
        if (_depth > 1 || root == null || root.IsDestroyed)
            return;
        if (_character is not { IsDestroyed: false } || !ReferenceEquals(_character.Slot, root))
        {
            _character = root.GetComponent<CharacterController>();
            _person = root.GetComponent<UserRoot>();
        }

        bool pulledElsewhere = _character != null && float3.Dot(_character.Up, float3.Up) < Level;
        if (!pulledElsewhere && !_held)
            return;

        var rotation = root.GlobalRotation;
        float3 rootUp = rotation * float3.Up;
        if (!pulledElsewhere && float3.Dot(rootUp, float3.Up) >= Level)
        {
            // a walk over a planets top is on world up for a frame and letting go moves everything the gait remembers
            // on world up for good, it lets go -xlinka
            double now = root.World?.Time.TotalTime ?? 0.0;
            if (double.IsNaN(_levelSince))
                _levelSince = now;
            if (now - _levelSince >= LetGoAfter)
            {
                _held = false;
                _levelSince = double.NaN;
                _turn = _back = floatQ.Identity;
                _shift = float3.Zero;
                return;
            }
        }
        else
        {
            _levelSince = double.NaN;
        }
        _held = true;

        float3 position = root.GlobalPosition;
        float3 seen = _turn * rootUp;
        if (float3.Dot(seen, float3.Up) < Level)
        {
            floatQ next = (CharacterMotion.Swing(seen, float3.Up, _turn * (rotation * float3.Backward)) * _turn).Normalized;
            float3 middle = _person is { IsDestroyed: false } ? (_person.HeadPosition + _person.GroundProjectedHeadPosition) * 0.5f : position;
            _shift += _turn * middle - next * middle;
            _turn = next;
            _back = next.Inverse;
            // a map turning a little each frame rounds the root back and forth by microns and the gait reads that as walking
            float3 drift = _turn * position + _shift - _inFrame;
            if (drift.LengthSquared < RoundingOnlySq)
                _shift -= drift;
        }
        _inFrame = _turn * position + _shift;

        _root = root;
        _savedPosition = root.LocalPosition.Value;
        _savedRotation = root.LocalRotation.Value;
        _inside = true;
        root.SetGlobalRotationSilently((_turn * rotation).Normalized);
        root.SetGlobalPositionSilently(_inFrame);
    }

    public void Leave()
    {
        if (--_depth > 0 || !_inside)
            return;
        _inside = false;
        var root = _root;
        _root = null;
        if (root == null || root.IsDestroyed)
            return;
        root.LocalRotation.SetValueSilently(_savedRotation, change: true);
        root.LocalPosition.SetValueSilently(_savedPosition, change: true);
    }

    public float3 PointOut(in float3 point) => _inside ? _back * (point - _shift) : point;

    public floatQ RotationOut(in floatQ rotation) => _inside ? (_back * rotation).Normalized : rotation;

    // raycast in frame space, through world space and back
    public PhysicsRaycastHit? Raycast(World world, float3 origin, float3 direction, IReadOnlyList<Slot>? exclude, float maxDistance)
    {
        if (!_inside)
            return world.Physics.Raycast(origin, direction, exclude, maxDistance);
        var hit = world.Physics.Raycast(PointOut(origin), _back * direction, exclude, maxDistance);
        if (hit is not { } struck)
            return null;
        struck.Point = _turn * struck.Point + _shift;
        struck.Normal = _turn * struck.Normal;
        return struck;
    }
}
