// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;
using System.Text.Json;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Input.Drivers;

// DreamAirTracking sends the same JSON to its VRCFT module and monitor
internal readonly record struct DreamAirFrame
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, MaxDepth = 8 };

    public required bool EyeTrackingEnabled { get; init; }
    public bool EyeExpressionEnabled { get; init; }
    public bool PupilDiameterEnabled { get; init; }
    public required Eye Left { get; init; }
    public required Eye Right { get; init; }

    public readonly record struct Eye
    {
        public required bool Found { get; init; }
        public required float Confidence { get; init; }
        public required float NormalizedX { get; init; }
        public required float NormalizedY { get; init; }
        public required float Openness { get; init; }
        public float Wide { get; init; }
        public float Squint { get; init; }
        public bool PupilDiameterFound { get; init; }
        public bool PupilDiameterQuality { get; init; }
        public float PupilDiameterNormalized { get; init; }

        internal bool Valid => float.IsFinite(Confidence) && float.IsFinite(NormalizedX) && float.IsFinite(NormalizedY)
            && float.IsFinite(Openness) && float.IsFinite(Wide) && float.IsFinite(Squint) && float.IsFinite(PupilDiameterNormalized);
        internal bool HasGaze => Found && Confidence > 0.05f && Openness >= 0.08f;
        internal Vector3 Gaze => Vector3.Normalize(new Vector3(Math.Clamp(NormalizedX, -1f, 1f), Math.Clamp(NormalizedY, -1f, 1f), -1f));
        internal float? Pupil => PupilDiameterFound && PupilDiameterQuality ? Unit(PupilDiameterNormalized) : null;
    }

    private static float Unit(float value) => Math.Clamp(value, 0f, 1f);

    internal static bool TryParse(ReadOnlySpan<byte> packet, out DreamAirFrame frame)
    {
        try
        {
            frame = JsonSerializer.Deserialize<DreamAirFrame>(packet, Options);
            return frame.Left.Valid && frame.Right.Valid;
        }
        catch (JsonException)
        {
            frame = default;
            return false;
        }
    }

    internal void Apply(ref EyeReading reading)
    {
        // a wink loses one pupil. a blink loses both, so keep the last gaze until they reopen
        if (Left.HasGaze || Right.HasGaze)
        {
            reading.LeftGaze = Left.HasGaze ? Left.Gaze : Right.Gaze;
            reading.RightGaze = Right.HasGaze ? Right.Gaze : reading.LeftGaze;
            reading.CombinedGaze = Vector3.Normalize(reading.LeftGaze + reading.RightGaze);
        }

        reading.LeftOpenness = Unit(Left.Openness);
        reading.RightOpenness = Unit(Right.Openness);
        reading.LeftWiden = EyeExpressionEnabled ? Unit(Left.Wide) : 0f;
        reading.RightWiden = EyeExpressionEnabled ? Unit(Right.Wide) : 0f;
        reading.LeftSqueeze = EyeExpressionEnabled ? Unit(Left.Squint) : 0f;
        reading.RightSqueeze = EyeExpressionEnabled ? Unit(Right.Squint) : 0f;
        if (!PupilDiameterEnabled)
            reading.PupilDilation = 0f;
        else if (Left.Pupil is float left && Right.Pupil is float right)
            reading.PupilDilation = (left + right) * 0.5f;
        else
            reading.PupilDilation = Left.Pupil ?? Right.Pupil ?? reading.PupilDilation;
    }
}
