// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Input;

public enum MouthShape
{
    JawOpen,
    JawLeft,
    JawRight,
    JawForward,
    MouthPucker,
    MouthWide,
    SmileLeft,
    SmileRight,
    FrownLeft,
    FrownRight,
    UpperUp,
    LowerDown,
    CheekPuff,
    TongueOut,

    // extra lip tracker channels, split where the set above averages a pair or has none
    // 0 when the tracker has no reading. ordinal is the mouth stream index, append only
    UpperUpLeft,
    UpperUpRight,
    LowerDownLeft,
    LowerDownRight,
    CheekPuffLeft,
    CheekPuffRight,
    CheekSuck,
    // lip shifted toward the wearer's left/right
    UpperLipLeft,
    UpperLipRight,
    LowerLipLeft,
    LowerLipRight,
    UpperLipOverturn,
    LowerLipOverturn,
    UpperLipInside,
    LowerLipInside,
    LowerLipOverlay,
    // TongueOut is the first step out, this is the rest
    TongueExtend,
    TongueUp,
    TongueDown,
    TongueLeft,
    TongueRight,
    TongueRoll,
    TongueUpLeft,
    TongueUpRight,
    TongueDownLeft,
    TongueDownRight,
    DimpleLeft,
    DimpleRight,
    PressLeft,
    PressRight,
    NoseSneerLeft,
    NoseSneerRight,
    // upper lip pushed up from below, the lower lip's version is LowerLipOverlay
    UpperLipShrug,
    // lips held together over an open jaw, never more than JawOpen. JawOpen is the jaw alone, an avatar with no
    // closing shape takes the lip gap JawOpen - MouthClosed instead -xlinka
    MouthClosed
}

// untracked mouth weights stay zero until the hardware hook publishes a sample - xlinka
public class MouthDevice : InputDevice
{
    public static readonly int ShapeCount = Enum.GetValues(typeof(MouthShape)).Length;

    private readonly float[] _weights = new float[ShapeCount];

    public bool IsTracking { get; set; }

    public bool IsWorn { get; set; } = true;

    public float TrackingConfidence { get; set; } = 1f;

    public IReadOnlyList<float> Weights => _weights;

    public float GetWeight(MouthShape shape)
    {
        int i = (int)shape;
        return (uint)i < (uint)_weights.Length ? _weights[i] : 0f;
    }

    public void SetWeight(MouthShape shape, float weight)
    {
        int i = (int)shape;
        if ((uint)i < (uint)_weights.Length)
            _weights[i] = weight;
    }

    public void ClearWeights() => Array.Clear(_weights, 0, _weights.Length);

    // only the current source may clear mouth state with higher rank preempting and equal rank retaining first claim - xlinka
    public const int RankHeadsetRuntime = 1;
    public const int RankBabble = 2;
    public const int RankExternalTracker = 3;

    public object? Owner { get; private set; }
    private int _rank;

    public bool TakeMouth(object source, int rank)
    {
        if (ReferenceEquals(Owner, source))
            return true;
        if (Owner != null && rank <= _rank)
            return false;
        // a new owner starts from rest, a channel it never writes would keep the last ones value
        if (Owner != null)
            ClearWeights();
        Owner = source;
        _rank = rank;
        return true;
    }

    public bool OwnsMouth(object source) => ReferenceEquals(Owner, source);

    public void ReleaseMouth(object source)
    {
        if (!ReferenceEquals(Owner, source))
            return;
        Owner = null;
        _rank = 0;
        IsTracking = false;
        ClearWeights();
    }
}
