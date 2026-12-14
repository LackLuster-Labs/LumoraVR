// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Input;

public interface ITrackedDevice : IInputDevice
{
    BodyNode CorrespondingBodyNode { get; }

    bool IsTracking { get; }

    // higher wins when several devices track one body node
    int Priority { get; }

    TrackingSpace TrackingSpace { get; }

    float3 RawPosition { get; }

    floatQ RawRotation { get; }

    float3 Position { get; }

    floatQ Rotation { get; }

    float3 BodyNodePositionOffset { get; }

    floatQ BodyNodeRotationOffset { get; }
}

// resolve the live tracking root because turning and teleporting can move it mid-frame - xlinka
public class TrackingSpace
{
    private Slot? _space;
    private float3 _position = float3.Zero;
    private floatQ _rotation = floatQ.Identity;
    private float _scale = 1f;

    public Slot? Space
    {
        get => _space != null && !_space.IsDestroyed ? _space : null;
        set => _space = value;
    }

    public float3 Position
    {
        get
        {
            var space = Space;
            if (space != null) _position = space.GlobalPosition;
            return _position;
        }
        set { _space = null; _position = value; }
    }

    public floatQ Rotation
    {
        get
        {
            var space = Space;
            if (space != null) _rotation = space.GlobalRotation;
            return _rotation;
        }
        set { _space = null; _rotation = value; }
    }

    public float Scale
    {
        get
        {
            var space = Space;
            if (space != null) _scale = space.GlobalScale.x;
            return _scale;
        }
        set { _space = null; _scale = value; }
    }

    public float3 Transform(float3 position)
    {
        return Position + Rotation * (position * Scale);
    }

    public floatQ Transform(floatQ rotation)
    {
        return Rotation * rotation;
    }
}
