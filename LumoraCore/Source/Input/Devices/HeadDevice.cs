// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Numerics;
using Lumora.Core.Input.Worn;

namespace Lumora.Core.Input;

public class HeadDevice : InputDevice
{
    // the runtime's raw name, empty until VR runs. WornNames turns it into something to show
    public string DeviceName { get; set; } = string.Empty;

    public string RuntimeName { get; set; } = string.Empty;

    private BatteryState _battery = BatteryState.Unknown;

    public BatteryState Battery { get => _battery; set => _battery = value; }

    // 0 to 1, -1 if not available
    public float BatteryLevel { get => _battery.Level; set => _battery.Level = value; }

    public Vector3 Position { get; set; }
    public Quaternion Rotation { get; set; }
    public Vector3 Velocity { get; set; }
    public Vector3 AngularVelocity { get; set; }

    public Vector3 LeftEyeGazeDirection { get; set; }
    public Vector3 RightEyeGazeDirection { get; set; }
    public Vector3 CombinedEyeGazeDirection { get; set; }
    public float LeftEyeOpenness { get; set; } = 1f;
    public float RightEyeOpenness { get; set; } = 1f;
    // 0..1, 0 constricted, 1 dilated, set by a face/eye tracker
    // left at 0 without one, EyeExpressionDriver fakes a subtle dilation then
    public float PupilDilation { get; set; }

    // 0..1 from a face tracker, stay 0 without one
    public float LeftEyeWiden { get; set; }
    public float RightEyeWiden { get; set; }
    public float LeftEyeSqueeze { get; set; }
    public float RightEyeSqueeze { get; set; }
    public float LeftEyeFrown { get; set; }
    public float RightEyeFrown { get; set; }

    public float IPD { get; set; } = 0.063f; // metres, default 63mm

    // metres to what the eyes look at when the source measures it, 0 otherwise
    public float EyeFocusDistance { get; set; }

    public float TrackingConfidence { get; set; } = 1f;

    public bool HasEyeTracking { get; set; }

    public bool IsWorn { get; set; } = true;

    // false until the VR driver sets it, true only while the headset is tracked
    public bool IsTracked { get; set; } = false;

    // ONE EYE SOURCE AT A TIME
    // a source takes the eyes, writes through WriteEyes, and only its own release clears them
    // higher rank takes over from lower, equal rank stays with the first. a source losing them never wipes what the
    // new one wrote -xlinka
    public const int RankHeadsetGaze = 1;
    public const int RankFaceTracker = 2;
    public const int RankEyeTracker = 3;
    public const int RankExternalTracker = 4;

    public object? EyeOwner { get; private set; }
    private int _eyeRank;
    private readonly EyeSmoothing _smoothing = new();

    public bool TakeEyes(object source, int rank)
    {
        if (ReferenceEquals(EyeOwner, source))
            return true;
        if (EyeOwner != null && rank <= _eyeRank)
            return false;
        EyeOwner = source;
        _eyeRank = rank;
        return true;
    }

    public bool OwnsEyes(object source) => ReferenceEquals(EyeOwner, source);

    public void WriteEyes(object source, in EyeReading reading)
    {
        if (ReferenceEquals(EyeOwner, source))
            _smoothing.Apply(this, in reading);
    }

    public void ReleaseEyes(object source)
    {
        if (ReferenceEquals(EyeOwner, source))
            ClearEyes();
    }

    // source released, eyes open, untracked, every channel reset
    // a gaze-only driver that takes over never writes the expression channels, stale ones would stay on the avatar
    public void ClearEyes()
    {
        EyeOwner = null;
        _eyeRank = 0;
        _smoothing.Reset();
        HasEyeTracking = false;
        LeftEyeGazeDirection = Vector3.Zero;
        RightEyeGazeDirection = Vector3.Zero;
        CombinedEyeGazeDirection = Vector3.Zero;
        LeftEyeOpenness = 1f;
        RightEyeOpenness = 1f;
        PupilDilation = 0f;
        LeftEyeWiden = 0f;
        RightEyeWiden = 0f;
        LeftEyeSqueeze = 0f;
        RightEyeSqueeze = 0f;
        LeftEyeFrown = 0f;
        RightEyeFrown = 0f;
        EyeFocusDistance = 0f;
    }

    // view forward is local -Z
    public Vector3 Forward => Vector3.Transform(-Vector3.UnitZ, Rotation);

    public Vector3 Up => Vector3.Transform(Vector3.UnitY, Rotation);

    public Vector3 Right => Vector3.Transform(Vector3.UnitX, Rotation);
}
