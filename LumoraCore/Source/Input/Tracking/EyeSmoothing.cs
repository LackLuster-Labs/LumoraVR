// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Numerics;

namespace Lumora.Core.Input;

// smooth once at device input so preview, avatar and network use the same result
// speed 1 passes through and pupils remain unsmoothed - xlinka
internal sealed class EyeSmoothing
{
    private const float SlowestGaze = 0.25f;
    private const float SlowestLids = 0.1f;
    private const float LongestStep = 0.1f;

    private EyeReading _shown;
    private bool _primed;
    private long _lastTicks;

    public void Reset() => _primed = false;

    public void Apply(HeadDevice head, in EyeReading reading)
    {
        long now = Stopwatch.GetTimestamp();
        if (!_primed)
        {
            // a new source starts at its own reading, no slide from where the last one left the eyes
            _primed = true;
            _shown = reading;
        }
        else
        {
            float dt = System.Math.Clamp((float)((now - _lastTicks) / (double)Stopwatch.Frequency), 0f, LongestStep);
            float gaze = Share(EngineSettings.EyeSpeed, SlowestGaze, dt);
            float lids = Share(EngineSettings.BlinkSpeed, SlowestLids, dt);
            _shown.LeftGaze = Toward(_shown.LeftGaze, reading.LeftGaze, gaze);
            _shown.RightGaze = Toward(_shown.RightGaze, reading.RightGaze, gaze);
            _shown.CombinedGaze = Toward(_shown.CombinedGaze, reading.CombinedGaze, gaze);
            _shown.LeftOpenness += (reading.LeftOpenness - _shown.LeftOpenness) * lids;
            _shown.RightOpenness += (reading.RightOpenness - _shown.RightOpenness) * lids;
            _shown.LeftWiden += (reading.LeftWiden - _shown.LeftWiden) * lids;
            _shown.RightWiden += (reading.RightWiden - _shown.RightWiden) * lids;
            _shown.LeftSqueeze += (reading.LeftSqueeze - _shown.LeftSqueeze) * lids;
            _shown.RightSqueeze += (reading.RightSqueeze - _shown.RightSqueeze) * lids;
            _shown.LeftFrown += (reading.LeftFrown - _shown.LeftFrown) * lids;
            _shown.RightFrown += (reading.RightFrown - _shown.RightFrown) * lids;
            _shown.PupilDilation = reading.PupilDilation;
            _shown.FocusDistance = reading.FocusDistance > 0f && _shown.FocusDistance > 0f
                ? _shown.FocusDistance + (reading.FocusDistance - _shown.FocusDistance) * gaze
                : reading.FocusDistance;
        }
        _lastTicks = now;

        head.HasEyeTracking = true;
        head.LeftEyeGazeDirection = _shown.LeftGaze;
        head.RightEyeGazeDirection = _shown.RightGaze;
        head.CombinedEyeGazeDirection = _shown.CombinedGaze;
        head.LeftEyeOpenness = _shown.LeftOpenness;
        head.RightEyeOpenness = _shown.RightOpenness;
        head.PupilDilation = _shown.PupilDilation;
        head.LeftEyeWiden = _shown.LeftWiden;
        head.RightEyeWiden = _shown.RightWiden;
        head.LeftEyeSqueeze = _shown.LeftSqueeze;
        head.RightEyeSqueeze = _shown.RightSqueeze;
        head.LeftEyeFrown = _shown.LeftFrown;
        head.RightEyeFrown = _shown.RightFrown;
        head.EyeFocusDistance = _shown.FocusDistance;
    }

    // fraction of the way to the reading covered this frame, all of it at full speed
    private static float Share(float speed, float slowest, float dt)
    {
        float seconds = (1f - System.Math.Clamp(speed, 0f, 1f)) * slowest;
        return seconds <= 1e-4f ? 1f : 1f - MathF.Exp(-dt / seconds);
    }

    // a single-ray source leaves the per-eye fields empty, empty passes through, never blended
    private static Vector3 Toward(Vector3 from, Vector3 to, float share)
    {
        if (share >= 1f || from.LengthSquared() < 1e-6f || to.LengthSquared() < 1e-6f)
            return to;
        var blended = Vector3.Lerp(from, to, share);
        return blended.LengthSquared() > 1e-8f ? Vector3.Normalize(blended) : to;
    }
}
