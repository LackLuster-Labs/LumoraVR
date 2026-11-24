// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Face")]
public class EyeStreamManager : UserRootComponent
{
    private const string GazeStreamName = "Eye.Gaze";       // [0]=left dir, [1]=right dir, [2]=combined dir
    private const string StateStreamName = "Eye.State";     // x=left openness, y=right openness, z=pupil
    private const string ExprStreamName = "Eye.Expr";       // [0]=left (widen,squeeze,frown), [1]=right
    private const string TrackingName = "Eye.Tracking";
    private const uint StreamPeriod = 2; // every other sync tick

    private Float3ArrayValueStream _gaze = null!;
    private Float3ValueStream _state = null!;
    private Float3ArrayValueStream _expr = null!;
    private BoolValueStream _tracking = null!;
    private User? _streamUser;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!IsUnderLocalUser)
            return;

        EnsureStreams();
        if (_gaze == null || !_gaze.IsLocal)
            return;
        // behind another world the stream keeps sending the last look, see ReadsLive
        if (!ReadsLive)
            return;

        var head = Engine.Current?.InputInterface?.HeadDevice;
        bool tracking = LiveEyes(head);
        if (_tracking != null)
            _tracking.Value = tracking;
        if (!tracking)
            return;

        _gaze[0] = ToFloat3(head!.LeftEyeGazeDirection);
        _gaze[1] = ToFloat3(head.RightEyeGazeDirection);
        _gaze[2] = ToFloat3(head.CombinedEyeGazeDirection);
        if (_state != null)
            _state.Value = new float3(head.LeftEyeOpenness, head.RightEyeOpenness, head.PupilDilation);
        if (_expr != null)
        {
            _expr[0] = new float3(head.LeftEyeWiden, head.LeftEyeSqueeze, head.LeftEyeFrown);
            _expr[1] = new float3(head.RightEyeWiden, head.RightEyeSqueeze, head.RightEyeFrown);
        }
    }

    public bool IsTracking
    {
        get
        {
            if (ReadsLive)
                return LiveEyes(Engine.Current?.InputInterface?.HeadDevice);
            EnsureStreams();
            // the flag and the readings arrive separately, tracking with no readings yet reads as shut eyes for a
            // frame or two
            return _tracking is { Active: true, HasValidData: true } && _tracking.Value && _state is { HasValidData: true };
        }
    }

    // dont gate on IsWorn, the bloody VR driver writes it false every flat frame. eye sources drop HasEyeTracking
    // themselves -xlinka
    private static bool LiveEyes(HeadDevice? head) => head != null && head.HasEyeTracking;

    // the owner reads its live eyes only while this world takes live tracking. behind another world it reads what its
    // own stream last sent like everyone else, so the eyes hold where they were -xlinka
    private bool ReadsLive => IsUnderLocalUser && World is { TakesLiveTracking: true };

    public bool TryGetCombinedGaze(out float3 direction)
    {
        direction = float3.Backward;
        if (!IsTracking)
            return false;

        if (ReadsLive)
        {
            var head = Engine.Current?.InputInterface?.HeadDevice;
            if (head == null)
                return false;
            direction = ToFloat3(head.CombinedEyeGazeDirection);
            return true;
        }

        EnsureStreams();
        if (_gaze is not { Active: true, HasValidData: true } || _gaze.Count < 3)
            return false;
        direction = _gaze[2];
        return true;
    }

    // 0..1, 1 = fully open, open when unfed
    public float Openness
    {
        get
        {
            if (ReadsLive)
            {
                var head = Engine.Current?.InputInterface?.HeadDevice;
                if (head == null)
                    return 1f;
                return (head.LeftEyeOpenness + head.RightEyeOpenness) * 0.5f;
            }
            EnsureStreams();
            if (_state == null || !_state.HasValidData)
                return 1f;
            var s = _state.Value;
            return (s.x + s.y) * 0.5f;
        }
    }

    // 0..1, open when unfed. dont average the eyes, a wink closes both halfway
    public float GetOpenness(Chirality side)
    {
        if (ReadsLive)
        {
            var head = Engine.Current?.InputInterface?.HeadDevice;
            if (head == null)
                return 1f;
            return side == Chirality.Left ? head.LeftEyeOpenness : head.RightEyeOpenness;
        }
        EnsureStreams();
        if (_state == null || !_state.HasValidData)
            return 1f;
        var s = _state.Value;
        return side == Chirality.Left ? s.x : s.y;
    }

    // 0..1, 0 = constricted, 0 when unfed
    public float Pupil
    {
        get
        {
            if (ReadsLive)
                return Engine.Current?.InputInterface?.HeadDevice?.PupilDilation ?? 0f;
            EnsureStreams();
            return _state != null && _state.HasValidData ? _state.Value.z : 0f;
        }
    }

    public float GetWiden(Chirality side) => GetExpr(side, 0);
    public float GetSqueeze(Chirality side) => GetExpr(side, 1);
    public float GetFrown(Chirality side) => GetExpr(side, 2);

    private float GetExpr(Chirality side, int component)
    {
        if (ReadsLive)
        {
            var head = Engine.Current?.InputInterface?.HeadDevice;
            if (head == null)
                return 0f;
            return side == Chirality.Left
                ? (component == 0 ? head.LeftEyeWiden : component == 1 ? head.LeftEyeSqueeze : head.LeftEyeFrown)
                : (component == 0 ? head.RightEyeWiden : component == 1 ? head.RightEyeSqueeze : head.RightEyeFrown);
        }

        EnsureStreams();
        if (_expr is not { Active: true, HasValidData: true } || _expr.Count < 2)
            return 0f;
        var v = _expr[side == Chirality.Left ? 0 : 1];
        return component == 0 ? v.x : component == 1 ? v.y : v.z;
    }

    private void EnsureStreams()
    {
        var user = Slot?.ActiveUserRoot?.ActiveUser;
        // gaze can arrive before state, expressions or the tracking flag so keep resolving missing streams, drop the
        // cached set when its user or streams get replaced
        if (user == _streamUser && _gaze is { IsRemoved: false } && _state is { IsRemoved: false }
            && _expr is { IsRemoved: false } && _tracking is { IsRemoved: false })
            return;

        _streamUser = user;
        if (user == null)
        {
            _gaze = _expr = null!;
            _state = null!;
            _tracking = null!;
            return;
        }

        if (IsUnderLocalUser)
        {
            _gaze = user.GetStreamOrAdd<Float3ArrayValueStream>(GazeStreamName, s =>
            {
                s.Count = 3;
                s.Encoding = ValueEncoding.Quantized;
                s.FullFrameBits = 10;
                s.FullFrameMin = new float3(-1f, -1f, -1f);
                s.FullFrameMax = new float3(1f, 1f, 1f);
                s.SetInterpolation();
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = Lumora.Core.Networking.Session.StreamInterest.PoseGroup;
            });
            _state = user.GetStreamOrAdd<Float3ValueStream>(StateStreamName, s =>
            {
                s.SetInterpolation();
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = Lumora.Core.Networking.Session.StreamInterest.PoseGroup;
            });
            _expr = user.GetStreamOrAdd<Float3ArrayValueStream>(ExprStreamName, s =>
            {
                s.Count = 2;
                // a byte a weight, only those off rest
                s.Encoding = ValueEncoding.Bytes;
                s.FullFrameBits = 8;
                s.FullFrameMin = float3.Zero;
                s.FullFrameMax = new float3(1f, 1f, 1f);
                s.SetInterpolation();
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = Lumora.Core.Networking.Session.StreamInterest.PoseGroup;
            });
            _tracking = user.GetStreamOrAdd<BoolValueStream>(TrackingName, s => { s.SetUpdatePeriod(StreamPeriod, 0); s.Group = Lumora.Core.Networking.Session.StreamInterest.PoseGroup; });
        }
        else
        {
            _gaze = user.GetStream<Float3ArrayValueStream>(s => s.Name == GazeStreamName)!;
            _state = user.GetStream<Float3ValueStream>(s => s.Name == StateStreamName)!;
            _expr = user.GetStream<Float3ArrayValueStream>(s => s.Name == ExprStreamName)!;
            _tracking = user.GetStream<BoolValueStream>(s => s.Name == TrackingName)!;
        }
    }

    private static float3 ToFloat3(System.Numerics.Vector3 v) => new float3(v.X, v.Y, v.Z);
}
