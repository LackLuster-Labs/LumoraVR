// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Input.Drivers;

// the face part of the block the Virtual Desktop Streamer shares, as its own face tracking module publishes it: four flags,
// 70 expression weights in the order of XrFaceExpression2FB and one pose per eye, relative to the head
internal sealed class VirtualDesktopFaceData
{
    public const int Size = 360;

    private const int FaceFlags = 0, EyeShapesValid = 1, Weights = 4, LeftEyeValid = 292, RightEyeValid = 293;
    private const int LeftEyeTurn = 296, RightEyeTurn = 324;
    private const int WeightCount = 70;
    private const byte FaceFlag = 1, TongueDirections = 2;

    // a gaze lost for less than this is a blink, the eyes stay where they looked
    private const long BlinkMs = 500;
    // without a gaze the look weights stand in, full weight read as this far off centre
    private static readonly float LookTan = MathF.Tan(30f * MathF.PI / 180f);

    private enum W
    {
        BrowLowererL = 0, BrowLowererR = 1, CheekPuffL = 2, CheekPuffR = 3, CheekSuckL = 6, CheekSuckR = 7,
        ChinRaiserB = 8, ChinRaiserT = 9, DimplerL = 10, DimplerR = 11, EyesClosedL = 12, EyesClosedR = 13,
        LookDownL = 14, LookDownR = 15, LookLeftL = 16, LookLeftR = 17, LookRightL = 18, LookRightR = 19, LookUpL = 20, LookUpR = 21,
        JawDrop = 24, JawLeft = 25, JawRight = 26, JawThrust = 27, LidTightenerL = 28, LidTightenerR = 29,
        LipCornerDepressorL = 30, LipCornerDepressorR = 31, LipCornerPullerL = 32, LipCornerPullerR = 33,
        LipFunnelerLb = 34, LipFunnelerLt = 35, LipFunnelerRb = 36, LipFunnelerRt = 37, LipPressorL = 38, LipPressorR = 39,
        LipPuckerL = 40, LipPuckerR = 41, LipStretcherL = 42, LipStretcherR = 43, LipSuckLb = 44, LipSuckLt = 45, LipSuckRb = 46, LipSuckRt = 47,
        LipsToward = 50, LowerLipDepressorL = 51, LowerLipDepressorR = 52, MouthLeft = 53, MouthRight = 54,
        NoseWrinklerL = 55, NoseWrinklerR = 56, UpperLidRaiserL = 59, UpperLidRaiserR = 60, UpperLipRaiserL = 61, UpperLipRaiserR = 62,
        TongueTipAlveolar = 64, TongueOut = 68,
        // with the directions flag the tongue slots hold these five instead
        TurnedOut = 63, TurnedLeft = 64, TurnedRight = 65, TurnedUp = 66, TurnedDown = 67,
    }

    private readonly float[] _weights = new float[WeightCount];
    private byte _flags;
    private bool _eyeShapes, _left, _right;
    private Vector3 _leftGaze, _rightGaze;
    private long _gazeAt;

    public bool HasFace => (_flags & FaceFlag) != 0;

    // a gaze alone would leave the lids wide open for good, that case is better off with the headset's own gaze source
    public bool HasEyes => _eyeShapes;

    public void Read(ReadOnlySpan<byte> block, long now)
    {
        _flags = block[FaceFlags];
        _eyeShapes = block[EyeShapesValid] != 0;
        var weights = MemoryMarshal.Cast<byte, float>(block.Slice(Weights, WeightCount * sizeof(float)));
        for (int i = 0; i < WeightCount; i++)
            _weights[i] = float.IsFinite(weights[i]) ? Math.Clamp(weights[i], 0f, 1f) : 0f;
        _left = block[LeftEyeValid] != 0 && Forward(block[LeftEyeTurn..], ref _leftGaze);
        _right = block[RightEyeValid] != 0 && Forward(block[RightEyeTurn..], ref _rightGaze);
        if (!_left && !_right)
            return;
        _gazeAt = now;
        if (!_left)
            _leftGaze = _rightGaze;
        else if (!_right)
            _rightGaze = _leftGaze;
    }

    private static bool Forward(ReadOnlySpan<byte> at, ref Vector3 gaze)
    {
        var q = MemoryMarshal.Read<Quaternion>(at);
        float length = q.LengthSquared();
        if (!float.IsFinite(length) || length < 0.5f)
            return false;
        gaze = Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, Quaternion.Normalize(q)));
        return true;
    }

    public void Clear()
    {
        Array.Clear(_weights);
        _flags = 0;
        _eyeShapes = _left = _right = false;
        _gazeAt = 0;
    }

    public void WriteEyes(ref EyeReading reading, long now)
    {
        if (_gazeAt != 0 && now - _gazeAt <= BlinkMs)
        {
            reading.LeftGaze = _leftGaze;
            reading.RightGaze = _rightGaze;
        }
        else
        {
            reading.LeftGaze = Look(Get(W.LookRightL) - Get(W.LookLeftL), Get(W.LookUpL) - Get(W.LookDownL));
            reading.RightGaze = Look(Get(W.LookRightR) - Get(W.LookLeftR), Get(W.LookUpR) - Get(W.LookDownR));
        }
        var middle = reading.LeftGaze + reading.RightGaze;
        reading.CombinedGaze = middle.LengthSquared() > 1e-6f ? Vector3.Normalize(middle) : -Vector3.UnitZ;

        // a squeezed lid reads a little short of closed
        reading.LeftOpenness = 1f - MathF.Min(Get(W.EyesClosedL) * (1f + Get(W.LidTightenerL)), 1f);
        reading.RightOpenness = 1f - MathF.Min(Get(W.EyesClosedR) * (1f + Get(W.LidTightenerR)), 1f);
        reading.LeftWiden = Get(W.UpperLidRaiserL);
        reading.RightWiden = Get(W.UpperLidRaiserR);
        reading.LeftSqueeze = Get(W.LidTightenerL);
        reading.RightSqueeze = Get(W.LidTightenerR);
        reading.LeftFrown = Get(W.BrowLowererL);
        reading.RightFrown = Get(W.BrowLowererR);
    }

    private static Vector3 Look(float right, float up) => Vector3.Normalize(new Vector3(right * LookTan, up * LookTan, -1f));

    public void WriteMouth(MouthDevice mouth)
    {
        mouth.ClearWeights();
        mouth.SetWeight(MouthShape.JawOpen, Get(W.JawDrop));
        mouth.SetWeight(MouthShape.MouthClosed, MathF.Min(Get(W.LipsToward), Get(W.JawDrop)));
        mouth.SetWeight(MouthShape.JawLeft, Get(W.JawLeft));
        mouth.SetWeight(MouthShape.JawRight, Get(W.JawRight));
        mouth.SetWeight(MouthShape.JawForward, Get(W.JawThrust));
        mouth.SetWeight(MouthShape.MouthPucker, Mean(W.LipPuckerL, W.LipPuckerR));
        mouth.SetWeight(MouthShape.MouthWide, Mean(W.LipStretcherL, W.LipStretcherR));
        Pair(mouth, MouthShape.SmileLeft, MouthShape.SmileRight, W.LipCornerPullerL, W.LipCornerPullerR);
        Pair(mouth, MouthShape.FrownLeft, MouthShape.FrownRight, W.LipCornerDepressorL, W.LipCornerDepressorR);
        Pair(mouth, MouthShape.DimpleLeft, MouthShape.DimpleRight, W.DimplerL, W.DimplerR);
        Pair(mouth, MouthShape.PressLeft, MouthShape.PressRight, W.LipPressorL, W.LipPressorR);
        Pair(mouth, MouthShape.NoseSneerLeft, MouthShape.NoseSneerRight, W.NoseWrinklerL, W.NoseWrinklerR);

        // wrinkling the nose drags the upper lip's number up with it
        float upLeft = MathF.Max(0f, Get(W.UpperLipRaiserL) - Get(W.NoseWrinklerL));
        float upRight = MathF.Max(0f, Get(W.UpperLipRaiserR) - Get(W.NoseWrinklerR));
        mouth.SetWeight(MouthShape.UpperUpLeft, upLeft);
        mouth.SetWeight(MouthShape.UpperUpRight, upRight);
        mouth.SetWeight(MouthShape.UpperUp, (upLeft + upRight) * 0.5f);
        Pair(mouth, MouthShape.LowerDownLeft, MouthShape.LowerDownRight, W.LowerLipDepressorL, W.LowerLipDepressorR);
        mouth.SetWeight(MouthShape.LowerDown, Mean(W.LowerLipDepressorL, W.LowerLipDepressorR));

        Pair(mouth, MouthShape.CheekPuffLeft, MouthShape.CheekPuffRight, W.CheekPuffL, W.CheekPuffR);
        mouth.SetWeight(MouthShape.CheekPuff, Mean(W.CheekPuffL, W.CheekPuffR));
        mouth.SetWeight(MouthShape.CheekSuck, Mean(W.CheekSuckL, W.CheekSuckR));
        Pair(mouth, MouthShape.UpperLipLeft, MouthShape.UpperLipRight, W.MouthLeft, W.MouthRight);
        Pair(mouth, MouthShape.LowerLipLeft, MouthShape.LowerLipRight, W.MouthLeft, W.MouthRight);
        mouth.SetWeight(MouthShape.UpperLipOverturn, Mean(W.LipFunnelerLt, W.LipFunnelerRt));
        mouth.SetWeight(MouthShape.LowerLipOverturn, Mean(W.LipFunnelerLb, W.LipFunnelerRb));
        // a raised upper lip can't be tucked in, the tracker reports both
        mouth.SetWeight(MouthShape.UpperLipInside, (Tucked(W.LipSuckLt, W.UpperLipRaiserL) + Tucked(W.LipSuckRt, W.UpperLipRaiserR)) * 0.5f);
        mouth.SetWeight(MouthShape.LowerLipInside, Mean(W.LipSuckLb, W.LipSuckRb));
        mouth.SetWeight(MouthShape.LowerLipOverlay, Get(W.ChinRaiserB));
        mouth.SetWeight(MouthShape.UpperLipShrug, Get(W.ChinRaiserT));

        bool turned = (_flags & TongueDirections) != 0;
        float tongue = Get(turned ? W.TurnedOut : W.TongueOut);
        mouth.SetWeight(MouthShape.TongueOut, tongue);
        mouth.SetWeight(MouthShape.TongueExtend, tongue);
        mouth.SetWeight(MouthShape.TongueUp, Get(turned ? W.TurnedUp : W.TongueTipAlveolar));
        if (turned)
        {
            mouth.SetWeight(MouthShape.TongueLeft, Get(W.TurnedLeft));
            mouth.SetWeight(MouthShape.TongueRight, Get(W.TurnedRight));
            mouth.SetWeight(MouthShape.TongueDown, Get(W.TurnedDown));
        }
        mouth.IsTracking = true;
        mouth.IsWorn = true;
    }

    private void Pair(MouthDevice mouth, MouthShape left, MouthShape right, W fromLeft, W fromRight)
    {
        mouth.SetWeight(left, Get(fromLeft));
        mouth.SetWeight(right, Get(fromRight));
    }

    private float Tucked(W lip, W raised) => MathF.Min(Get(lip), 1f - MathF.Pow(Get(raised), 1f / 6f));
    private float Mean(W left, W right) => (Get(left) + Get(right)) * 0.5f;
    private float Get(W weight) => _weights[(int)weight];
}
