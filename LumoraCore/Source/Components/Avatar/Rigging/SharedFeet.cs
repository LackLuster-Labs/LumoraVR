// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components.Avatar;

// User-root coordinates. Uses the body sync group so feet and their root arrive in the same message.
public sealed class SharedFeet
{
    private const string LeftName = "Feet.Left", RightName = "Feet.Right";
    private const string LeftTurnName = "Feet.LeftTurn", RightTurnName = "Feet.RightTurn";
    private const string LiftName = "Feet.Lift";
    // same steps as the tracked head and hands
    private const int PlaceBits = 24;
    private const float PlaceReach = 1024f;
    private const int TurnBits = 16;
    private const int LiftBits = 12;

    private User? _user;
    private Float3ValueStream? _left, _right, _lift;
    private FloatQValueStream? _leftTurn, _rightTurn;

    private bool Open(User user, bool own)
    {
        if (ReferenceEquals(user, _user) && _left is { IsRemoved: false } && _right is { IsRemoved: false }
            && _leftTurn is { IsRemoved: false } && _rightTurn is { IsRemoved: false } && _lift is { IsRemoved: false })
            return true;
        _user = user;
        if (own)
        {
            _left = user.GetStreamOrAdd<Float3ValueStream>(LeftName, Place);
            _right = user.GetStreamOrAdd<Float3ValueStream>(RightName, Place);
            _leftTurn = user.GetStreamOrAdd<FloatQValueStream>(LeftTurnName, Turn);
            _rightTurn = user.GetStreamOrAdd<FloatQValueStream>(RightTurnName, Turn);
            _lift = user.GetStreamOrAdd<Float3ValueStream>(LiftName, s =>
            {
                s.Encoding = ValueEncoding.Quantized;
                s.FullFrameBits = LiftBits;
                s.FullFrameMin = float3.Zero;
                s.FullFrameMax = new float3(1f, 1f, 1f);
                s.SetUpdatePeriod(1, 0);
            });
        }
        else
        {
            _left = user.GetStream<Float3ValueStream>(s => s.Name == LeftName);
            _right = user.GetStream<Float3ValueStream>(s => s.Name == RightName);
            _leftTurn = user.GetStream<FloatQValueStream>(s => s.Name == LeftTurnName);
            _rightTurn = user.GetStream<FloatQValueStream>(s => s.Name == RightTurnName);
            _lift = user.GetStream<Float3ValueStream>(s => s.Name == LiftName);
        }
        return _left != null && _right != null && _leftTurn != null && _rightTurn != null && _lift != null;

        static void Place(Float3ValueStream s)
        {
            s.Encoding = ValueEncoding.Quantized;
            s.FullFrameBits = PlaceBits;
            s.FullFrameMin = new float3(-PlaceReach, -PlaceReach, -PlaceReach);
            s.FullFrameMax = new float3(PlaceReach, PlaceReach, PlaceReach);
            s.SetUpdatePeriod(1, 0);
        }

        static void Turn(FloatQValueStream s)
        {
            s.Encoding = ValueEncoding.Quantized;
            s.FullFrameBits = TurnBits;
            s.FullFrameMin = new floatQ(-1f, -1f, -1f, -1f);
            s.FullFrameMax = new floatQ(1f, 1f, 1f, 1f);
            s.SetUpdatePeriod(1, 0);
        }
    }

    // wearer, every gait frame. planted false means its gait isnt putting both feet down so the others go back to their own
    public void Send(User user, Slot root, bool planted, in float3 left, in floatQ leftTurn, float leftLift,
        in float3 right, in floatQ rightTurn, float rightLift)
    {
        if (!user.IsLocal || !Open(user, own: true))
            return;
        if (!planted)
        {
            Stop(user);
            return;
        }
        _left!.Value = root.GlobalPointToLocal(left);
        _right!.Value = root.GlobalPointToLocal(right);
        _leftTurn!.Value = root.GlobalRotationToLocal(leftTurn).Normalized;
        _rightTurn!.Value = root.GlobalRotationToLocal(rightTurn).Normalized;
        _lift!.Value = new float3(System.Math.Clamp(leftLift, 0f, 1f), System.Math.Clamp(rightLift, 0f, 1f), 1f);
    }

    public void Stop(User user)
    {
        if (!user.IsLocal || !Open(user, own: true))
            return;
        if (_lift!.Value.z != 0f)
            _lift.Value = float3.Zero;
    }

    // everyone else, false till the wearers feet are in and while its not sending them
    public bool TryRead(User user, Slot root, out float3 left, out floatQ leftTurn, out float leftLift,
        out float3 right, out floatQ rightTurn, out float rightLift)
    {
        left = right = float3.Zero;
        leftTurn = rightTurn = floatQ.Identity;
        leftLift = rightLift = 0f;
        if (!Open(user, own: false) || !_lift!.HasValidData || _lift.Value.z < 0.5f || !_left!.HasValidData || !_right!.HasValidData
            || !_leftTurn!.HasValidData || !_rightTurn!.HasValidData)
            return false;
        var lift = _lift.Value;
        left = root.LocalPointToGlobal(_left.Value);
        right = root.LocalPointToGlobal(_right.Value);
        leftTurn = root.LocalRotationToGlobal(_leftTurn.Value.Normalized).Normalized;
        rightTurn = root.LocalRotationToGlobal(_rightTurn.Value.Normalized).Normalized;
        leftLift = lift.x;
        rightLift = lift.y;
        return true;
    }
}
