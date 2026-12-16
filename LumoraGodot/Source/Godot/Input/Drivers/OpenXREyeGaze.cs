// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public static class OpenXREyeGaze
{
    // eye gaze extension finds its action BY NAME, openxr_eye_gaze_interaction.cpp does find_action("eye_gaze_pose"),
    // lovely
    // the action map needs a pose action of that exact name or no pose gets populated. the name lives here once -xlinka
    public const string ActionName = "eye_gaze_pose";

    public const string TrackerName = "/user/eyes_ext";

    private static bool _checked;
    private static bool _supported;
    private static XRPositionalTracker? _tracker;
    private static bool _warned;
    private static bool _announced;

    // reject runtimes advertising a head-fixed gaze ray on headsets without eye cameras - xlinka
    // require 0.1 degree of head-local movement while the head is still to avoid pose-lag false positives - xlinka
    // count only still time so long head turns do not invalidate tracking - xlinka
    private const long StaleAfterMs = 2000;
    private const float MovedDotGap = 1.5e-6f; // 1 - cos(0.1 degrees)
    private const float HeadStillDegreesPerSecond = 30f;
    private static System.Numerics.Vector3 _lastLocalForward;
    private static bool _haveLocalForward;
    private static bool _localForwardMoved;
    private static float _stillSinceMove;
    private static System.Numerics.Quaternion _lastHead;
    private static bool _headWasStill;
    private static bool _staleLogged;

    // eye ownership token on the head device, any richer tracker outranks it
    private static readonly HeadsetGazeSource Owner = new();

    public static IFaceSource Source => Owner;
    private static EyeReading _reading = EyeReading.Open;
    private const long NoGazeTellAfterMs = 15000;
    private static long _noGazeSinceMs;
    private static bool _gazeArrived;
    private static bool _toldNoGaze;

    // short gaze loss acts as a blink because this source has no eyelid values - xlinka
    // synthesize intervals if the runtime predicts through blinks, release on longer loss - xlinka
    private const long BlinkDropMaxMs = 450;
    private const float CloseSeconds = 0.06f;
    private const float OpenSeconds = 0.11f;
    private const float SyntheticHoldSeconds = 0.04f;
    private static long _dropStartMs = -1;
    private static long _lastBlinkMs;
    private static long _nextBlinkGapMs = 4000;
    private static float _openness = 1f;
    private static float _syntheticElapsed = -1f;
    private static long _lastUpdateMs;
    private static readonly System.Random _blinkRandom = new();

    public static bool IsSupported => _supported;

    // false too while the runtime hasnt been asked yet
    internal static bool RuledOut => _checked && !_supported;

    public static void Reset()
    {
        _checked = false;
        _supported = false;
        _tracker = null;
        _warned = false;
        _announced = false;
        _haveLocalForward = false;
        _localForwardMoved = false;
        _stillSinceMove = 0f;
        _headWasStill = false;
        _staleLogged = false;
        _noGazeSinceMs = 0;
        _gazeArrived = false;
        _toldNoGaze = false;
        _dropStartMs = -1;
        _openness = 1f;
        _syntheticElapsed = -1f;
        _lastUpdateMs = 0;
        _reading = EyeReading.Open;
    }

    // fills the head device eye fields. once a frame from the VR driver after the head pose is in, the gaze is
    // relative to the head
    public static void Update(HeadDevice headDevice)
    {
        if (headDevice == null)
            return;

        // off in Settings, nothing is read and eyes this held go back to procedural at once
        if (!Lumora.Core.EngineSettings.HeadsetEyeTracking)
        {
            Clear(headDevice);
            return;
        }

        // real per-eye hardware beats a combined ray, stand down while another source holds the eyes so the fields
        // aren't written twice a frame
        if (headDevice.EyeOwner != null && !headDevice.OwnsEyes(Owner))
        {
            _dropStartMs = -1;
            _syntheticElapsed = -1f;
            return;
        }

        if (!Resolve())
        {
            if (_supported)
                TellNoGaze(System.Environment.TickCount64);
            Clear(headDevice);
            return;
        }

        var tracker = _tracker;
        if (tracker == null)
        {
            Clear(headDevice);
            return;
        }

        long now = System.Environment.TickCount64;
        float dt = _lastUpdateMs == 0 ? 0f : System.Math.Clamp((now - _lastUpdateMs) / 1000f, 0f, 0.1f);
        _lastUpdateMs = now;

        // the tracker keeps a pose under its actions name. only default_pose, aim_pose and grip_pose get renamed to
        // default, aim, grip
        // so asking for "default" here finds fuck all and the gaze never goes live -xlinka
        var pose = tracker.GetPose(ActionName);
        if (pose == null || !pose.HasTrackingData)
        {
            TellNoGaze(now);
            // a live gaze dropping out briefly is a blink, keep the last gaze, close the lids, let go only once the
            // drop is too long for a blink
            if (headDevice.OwnsEyes(Owner))
            {
                if (_dropStartMs < 0)
                    _dropStartMs = now;
                if (now - _dropStartMs <= BlinkDropMaxMs)
                {
                    _syntheticElapsed = -1f;
                    _openness = System.Math.Max(0f, _openness - dt / CloseSeconds);
                    Write(headDevice);
                    return;
                }
            }
            Clear(headDevice);
            return;
        }
        _gazeArrived = true;
        if (_dropStartMs >= 0)
        {
            _dropStartMs = -1;
            _lastBlinkMs = now;
            _nextBlinkGapMs = NextBlinkGap();
        }

        var transform = pose.Transform;
        // -Z forward, both ours and godot's
        var forward = -transform.Basis.Z.Normalized();
        if (!forward.IsFinite() || forward.LengthSquared() < 0.5f)
        {
            Clear(headDevice);
            return;
        }

        // THE GAZE POSE IS IN PLAY SPACE AND THE FIELDS ARE HEAD-LOCAL
        // EyeGazeDriver reads head-relative, -Z forward, without the inverse head rotation head turns double on the eyes -xlinka
        var headInverse = System.Numerics.Quaternion.Conjugate(headDevice.Rotation);
        var localForward = ToHeadLocal(forward, headInverse);

        bool headStill = HeadStill(headDevice.Rotation, dt);
        bool stillAgain = headStill && _headWasStill;
        _headWasStill = headStill;

        // live = gaze still turning relative to the head, not only the runtime stamping the pose as tracked
        if (!_haveLocalForward)
        {
            _haveLocalForward = true;
            _lastLocalForward = localForward;
        }
        else if (1f - System.Numerics.Vector3.Dot(localForward, _lastLocalForward) > MovedDotGap)
        {
            _lastLocalForward = localForward;
            if (stillAgain)
            {
                _localForwardMoved = true;
                _stillSinceMove = 0f;
            }
        }
        if (stillAgain)
            _stillSinceMove += dt;
        if (!_localForwardMoved || _stillSinceMove * 1000f > StaleAfterMs)
        {
            Clear(headDevice);
            if (!_staleLogged && _stillSinceMove * 1000f > StaleAfterMs)
            {
                _staleLogged = true;
                LumoraLogger.Log("OpenXREyeGaze: the runtime reports a gaze that never moves; the procedural gaze stays in charge");
            }
            return;
        }

        if (!headDevice.TakeEyes(Owner, HeadDevice.RankHeadsetGaze))
            return;
        // one ray, no depth. per-eye fields stay empty and the eyes focus on whatever the ray lands on - xlinka
        _reading.CombinedGaze = localForward;

        // widen, squeeze, frown and pupil diameter arent in this extension so theyre left at rest. openness isnt
        // either but stuck at 1 means no blinks
        UpdateBlink(now, dt);
        Write(headDevice);

        if (!_announced)
        {
            _announced = true;
            LumoraLogger.Log("OpenXREyeGaze: eye tracking live");
        }
    }

    // head turned slower than a glance this frame. first frame has nothing to compare, counts as not still
    private static bool HeadStill(System.Numerics.Quaternion head, float dt)
    {
        var last = _lastHead;
        _lastHead = head;
        if (dt <= 0f)
            return false;
        float dot = System.Math.Abs(System.Numerics.Quaternion.Dot(head, last));
        float degrees = 2f * System.MathF.Acos(System.Math.Clamp(dot, 0f, 1f)) * 180f / System.MathF.PI;
        return degrees / dt < HeadStillDegreesPerSecond;
    }

    // out of VR nothing calls Update so a gaze from the last VR frame would sit on the device all flat session
    // holding the avatars eyes
    // called every flat frame by the VR driver, leaves another sources eyes alone -xlinka
    public static void Release(HeadDevice headDevice)
    {
        if (headDevice == null)
            return;
        Clear(headDevice);
        _haveLocalForward = false;
        _localForwardMoved = false;
        _stillSinceMove = 0f;
    }

    // supporting gaze and sending one are different things, without this log the second looks like nothing happening -xlinka
    private static void TellNoGaze(long now)
    {
        if (_gazeArrived || _toldNoGaze)
            return;
        if (_noGazeSinceMs == 0)
            _noGazeSinceMs = now;
        if (now - _noGazeSinceMs < NoGazeTellAfterMs)
            return;
        _toldNoGaze = true;
        LumoraLogger.Log($"OpenXREyeGaze: the runtime has sent no gaze yet. {NoGazeHint()}".TrimEnd());
    }

    private static void Clear(HeadDevice headDevice)
    {
        _dropStartMs = -1;
        _syntheticElapsed = -1f;
        if (!headDevice.OwnsEyes(Owner))
            return;
        // back to open so the procedural blink starts from open lids, not a half blink
        headDevice.ReleaseEyes(Owner);
        _openness = 1f;
        _reading = EyeReading.Open;
        _announced = false;
    }

    // lids reopen after a dropped-out blink ends, and a blink plays when the gaze has gone a natural interval without one
    private static void UpdateBlink(long now, float dt)
    {
        if (_syntheticElapsed >= 0f)
        {
            _syntheticElapsed += dt;
            float t = _syntheticElapsed;
            if (t < CloseSeconds)
                _openness = 1f - t / CloseSeconds;
            else if (t < CloseSeconds + SyntheticHoldSeconds)
                _openness = 0f;
            else if (t < CloseSeconds + SyntheticHoldSeconds + OpenSeconds)
                _openness = (t - CloseSeconds - SyntheticHoldSeconds) / OpenSeconds;
            else
            {
                _openness = 1f;
                _syntheticElapsed = -1f;
            }
            return;
        }

        if (_openness < 1f)
        {
            _openness = System.Math.Min(1f, _openness + dt / OpenSeconds);
            return;
        }

        if (_lastBlinkMs == 0)
            _lastBlinkMs = now;
        if (now - _lastBlinkMs >= _nextBlinkGapMs)
        {
            _syntheticElapsed = 0f;
            _lastBlinkMs = now;
            _nextBlinkGapMs = NextBlinkGap();
        }
    }

    private static long NextBlinkGap() => 2500 + _blinkRandom.Next(3500);

    private static void Write(HeadDevice headDevice)
    {
        _reading.LeftOpenness = _openness;
        _reading.RightOpenness = _openness;
        headDevice.WriteEyes(Owner, in _reading);
    }

    private static bool Resolve()
    {
        if (!_checked)
        {
            try
            {
                // only valid once OpenXR is up and this runs from the first VR frame, maybe before the session even
                // exists
                // never latch an early no or a supported headset stays unsupported for the whole bloody run -xlinka
                if (XRServer.FindInterface("OpenXR") is OpenXRInterface openxr && openxr.IsInitialized())
                {
                    _checked = true;
                    _supported = openxr.IsEyeGazeInteractionSupported();
                }
                else
                {
                    return false;
                }
            }
            catch (System.Exception ex)
            {
                LumoraLogger.Warn($"OpenXREyeGaze: could not ask about eye gaze support: {ex.Message}");
                _checked = true;
                _supported = false;
            }

            LumoraLogger.Log(_supported
                ? "OpenXREyeGaze: the runtime reports eye gaze support"
                : $"OpenXREyeGaze: this runtime has no eye gaze; the procedural gaze stays in charge. {NoGazeHint()}".TrimEnd());
        }

        if (!_supported)
            return false;

        if (_tracker != null && GodotObject.IsInstanceValid(_tracker))
            return true;

        // tracker appears when the runtime binds the interaction profile, can be several frames after session start,
        // so keep looking
        _tracker = XRServer.GetTracker(TrackerName) as XRPositionalTracker;
        if (_tracker == null && !_warned)
        {
            _warned = true;
            LumoraLogger.Warn(
                $"OpenXREyeGaze: the runtime supports eye gaze but no '{TrackerName}' tracker has appeared yet. " +
                $"The action map needs a pose action named '{ActionName}' bound to {TrackerName}/input/gaze_ext/pose.");
        }
        return _tracker != null;
    }

    private static string NoGazeHint()
    {
        var xr = XRServer.FindInterface("OpenXR");
        return HeadsetIdentity.NoGazeHint(GodotVRDriver.HeadsetOf(xr), GodotVRDriver.ReadSystemInfo(xr, "XRRuntimeName"));
    }

    // the runtime's gaze ray head-local for a source that holds the eyes itself and has lids but no ray of its own.
    // no staleness checks here, the caller has its own live data - xlinka
    public static bool TryHeadLocalGaze(HeadDevice headDevice, out System.Numerics.Vector3 gaze)
    {
        gaze = default;
        if (headDevice == null || !Resolve() || _tracker == null)
            return false;
        var pose = _tracker.GetPose(ActionName);
        if (pose == null || !pose.HasTrackingData)
            return false;
        var forward = -pose.Transform.Basis.Z.Normalized();
        if (!forward.IsFinite() || forward.LengthSquared() < 0.5f)
            return false;
        gaze = ToHeadLocal(forward, System.Numerics.Quaternion.Conjugate(headDevice.Rotation));
        return true;
    }

    private static System.Numerics.Vector3 ToEngine(Vector3 v)
        => new System.Numerics.Vector3(v.X, v.Y, v.Z);

    private static System.Numerics.Vector3 ToHeadLocal(Vector3 v, System.Numerics.Quaternion headInverse)
    {
        var world = ToEngine(v);
        // untracked head leaves rotation at identity, so the direction passes through unchanged instead of going zero
        var local = System.Numerics.Vector3.Transform(world, headInverse);
        return local.LengthSquared() > 1e-8f ? System.Numerics.Vector3.Normalize(local) : world;
    }
}
