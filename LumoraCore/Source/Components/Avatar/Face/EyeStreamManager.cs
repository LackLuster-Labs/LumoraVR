// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Face")]
public class EyeStreamManager : UserRootPart
{
    // [0] left, [1] right, [2] combined, head-local. left and right leave eyes HalfIpd either side of the view and
    // cross where the person looks - xlinka
    private const string GazeStreamName = "Eye.Gaze";
    private const string StateStreamName = "Eye.State";     // x=left openness, y=right openness, z=pupil
    private const string ExprStreamName = "Eye.Expr";       // [0]=left (widen,squeeze,frown), [1]=right
    private const string TrackingName = "Eye.Tracking";
    private const uint StreamPeriod = 2; // every other sync tick

    private Float3ArrayValueStream _gaze = null!;
    private Float3ValueStream _state = null!;
    private Float3ArrayValueStream _expr = null!;
    private BoolValueStream _tracking = null!;
    private User? _streamUser;

    // the wearer's focus, head-local metres at world scale, worked out once a frame from the tracker's own distance,
    // its two eye rays or a cast along the gaze - xlinka
    private float3 _focus;
    private float _focusDistance;
    private bool _haveFocus;
    private readonly List<Slot> _skip = new(1);
    private readonly List<User> _users = new();
    // eyes take about this long to refocus, a cast that jumps across an edge eases over instead of snapping
    private const float RefocusSeconds = 0.12f;
    private const float HeadRadius = 0.11f;
    // glasses or a hat brim on the wearer's own face are never what the eyes look at, held things in front are
    private const float FaceClear = 0.12f;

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
        if (!tracking || head == null)
        {
            _haveFocus = false;
            return;
        }

        var combined = Combined(head);
        var focus = Refocus(head, combined, delta);
        float half = EyeFocus.HalfIpd * Scale;
        _gaze[0] = Ray(focus, -half, combined);
        _gaze[1] = Ray(focus, half, combined);
        _gaze[2] = combined;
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

    // the point both eyes look at, head-local metres at world scale with -Z forward. a viewer crosses the two eye rays
    // the wearer sent, so it lands where the wearer's own eyes do - xlinka
    public bool TryGetFocus(out float3 point)
    {
        point = float3.Backward * EyeFocus.Rest;
        if (!IsTracking)
            return false;
        float scale = Scale;
        if (ReadsLive)
        {
            var head = Engine.Current?.InputInterface?.HeadDevice;
            if (head == null)
                return false;
            point = _haveFocus ? _focus : Combined(head) * (EyeFocus.Rest * scale);
            return true;
        }

        EnsureStreams();
        if (_gaze is not { Active: true, HasValidData: true } || _gaze.Count < 3)
            return false;
        var combined = _gaze[2];
        if (!(combined.LengthSquared > 1e-6f))
            return false;
        combined = combined.Normalized;
        // rays that never meet in front are a far look
        float distance = EyeFocus.Converge(_gaze[0], _gaze[1], EyeFocus.HalfIpd * scale);
        if (!(distance > 0f))
            distance = EyeFocus.Far * scale;
        point = combined * System.Math.Clamp(distance, EyeFocus.Near * scale, EyeFocus.Far * scale);
        return true;
    }

    private float Scale
    {
        get
        {
            float scale = Slot?.ActiveUserRoot?.GlobalScale ?? 1f;
            return float.IsFinite(scale) && scale > 1e-4f ? scale : 1f;
        }
    }

    // a single ray if the source has one, else between the two eyes
    private static float3 Combined(HeadDevice head)
    {
        var combined = ToFloat3(head.CombinedEyeGazeDirection);
        if (!(combined.LengthSquared > 1e-6f))
            combined = ToFloat3(head.LeftEyeGazeDirection) + ToFloat3(head.RightEyeGazeDirection);
        return combined.LengthSquared > 1e-6f ? combined.Normalized : float3.Backward;
    }

    private static float3 Ray(float3 focus, float side, float3 fallback)
    {
        var ray = focus - new float3(side, 0f, 0f);
        return ray.LengthSquared > 1e-8f ? ray.Normalized : fallback;
    }

    // the tracker's own distance first, then where its two eye rays cross, then whatever the gaze lands on in the world.
    // a tracker that measures depth and lands on nothing is looking far, a bare ray rests a couple of metres out
    private float3 Refocus(HeadDevice head, float3 combined, float delta)
    {
        float scale = Scale;
        float near = EyeFocus.Near * scale, far = EyeFocus.Far * scale;
        var left = ToFloat3(head.LeftEyeGazeDirection);
        var right = ToFloat3(head.RightEyeGazeDirection);
        bool rays = left.LengthSquared > 1e-6f && right.LengthSquared > 1e-6f;
        float want = head.EyeFocusDistance > 0f ? head.EyeFocusDistance * scale : 0f;
        if (!(want > 0f) && rays)
            want = EyeFocus.Converge(left, right, EyeFocus.HalfIpd) * scale;
        if (!(want > 0f) || want > far)
            want = Cast(combined, far);
        if (!(want > 0f))
            want = (rays || head.EyeFocusDistance > 0f ? EyeFocus.Far : EyeFocus.Rest) * scale;
        want = System.Math.Clamp(want, near, far);

        // eased in log space so near and far refocus alike
        if (!_haveFocus || !(_focusDistance > 0f))
            _focusDistance = want;
        else
        {
            float k = 1f - MathF.Exp(-MathF.Max(delta, 0f) / RefocusSeconds);
            _focusDistance = MathF.Exp(MathF.Log(_focusDistance) + (MathF.Log(want) - MathF.Log(_focusDistance)) * k);
        }
        _focus = combined * _focusDistance;
        _haveFocus = true;
        return _focus;
    }

    // the nearest collider or other person's head along the gaze, the wearer's own avatar skipped. -1 for nothing
    private float Cast(float3 combined, float far)
    {
        var root = Slot?.ActiveUserRoot;
        var world = World;
        if (root == null || root.IsDestroyed || world == null)
            return -1f;
        var origin = root.HeadPosition;
        var dir = root.HeadRotation * combined;
        if (!(dir.LengthSquared > 1e-8f))
            return -1f;
        dir = dir.Normalized;
        float scale = Scale;
        float best = -1f, travelled = 0f;
        _skip.Clear();
        if (root.GetRegisteredComponent<AvatarEquipManager>()?.EquippedAvatar is { IsDestroyed: false } avatar)
            _skip.Add(avatar);
        for (int i = 0; i < 3 && travelled < far; i++)
        {
            if (!world.Physics.Raycast(origin + dir * travelled, dir, far - travelled, _skip, out var hit))
                break;
            float at = travelled + MathF.Max(hit.Distance, 0f);
            if (at < FaceClear * scale && hit.Slot != null && hit.Slot.IsDescendantOf(root.Slot))
            {
                travelled = at + 0.01f * scale;
                continue;
            }
            best = at;
            break;
        }
        _skip.Clear();

        world.GetAllUsers(_users);
        foreach (var user in _users)
        {
            var other = user?.Root ?? user?.UserRootRef.Target;
            if (other == null || other.IsDestroyed || ReferenceEquals(other, root) || other.Slot is not { IsActive: true })
                continue;
            float t = EyeFocus.HitSphere(origin, dir, other.HeadPosition, HeadRadius * MathF.Abs(other.GlobalScale));
            if (t > 0f && t <= far && (best < 0f || t < best))
                best = t;
        }
        _users.Clear();
        return best;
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
