// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Animation;

public enum AnimationTrackType : byte
{
    // keys carry an interpolation mode and optional tangents, samples blend between keys
    Curve = 0,

    Discrete = 1
}

// per key so one curve track can hold stepped and smooth sections without splitting
public enum KeyframeInterpolation : byte
{
    // hold until the next key
    Step = 0,

    // straight blend to the next key, slerp for rotations
    Linear = 1,

    // cubic Hermite through this key's out tangent and the next key's in tangent
    Cubic = 2,

    // eased blends to the next key, no tangents
    // anticipate/overshoot run past the keys, back a bit before leaving and past a bit before settling, so a gesture
    // reads as weight not a tween. rotations overshoot too
    EaseIn = 3,
    EaseOut = 4,
    EaseInOut = 5,
    Anticipate = 6,
    Overshoot = 7,
    AnticipateOvershoot = 8
}

// value type tag in the binary stream. these numbers are FILE FORMAT so never fucking renumber, only append
// only the primitives the data model holds, no double or half because no field uses one -xlinka
public enum AnimationElementType : byte
{
    Bool = 0,
    Int = 1,
    Long = 2,
    Float = 3,
    Float2 = 4,
    Float3 = 5,
    Float4 = 6,
    FloatQ = 7,
    Color = 8,
    ColorHDR = 9,
    String = 10
}

public static class KeyframeInterpolationExtensions
{
    public static bool RequiresTangents(this KeyframeInterpolation interpolation)
        => interpolation == KeyframeInterpolation.Cubic;

    public static bool IsEased(this KeyframeInterpolation interpolation)
        => interpolation >= KeyframeInterpolation.EaseIn && interpolation <= KeyframeInterpolation.AnticipateOvershoot;

    // reshapes 0..1 progress between keys. cubic eases, back curves use the usual 1.70158 swing, about 10% past the
    // key
    // the in-out one scaled by 1.525 so each half swings the same
    public static float Ease(this KeyframeInterpolation interpolation, float u)
    {
        const float back = 1.70158f;
        const float backInOut = back * 1.525f;
        switch (interpolation)
        {
            case KeyframeInterpolation.EaseIn:
                return u * u * u;
            case KeyframeInterpolation.EaseOut:
                {
                    float v = 1f - u;
                    return 1f - v * v * v;
                }
            case KeyframeInterpolation.EaseInOut:
                return u < 0.5f ? 4f * u * u * u : 1f - 4f * (1f - u) * (1f - u) * (1f - u);
            case KeyframeInterpolation.Anticipate:
                return u * u * ((back + 1f) * u - back);
            case KeyframeInterpolation.Overshoot:
                {
                    float v = u - 1f;
                    return 1f + v * v * ((back + 1f) * v + back);
                }
            case KeyframeInterpolation.AnticipateOvershoot:
                {
                    float v = u * 2f;
                    if (v < 1f)
                        return 0.5f * (v * v * ((backInOut + 1f) * v - backInOut));
                    v -= 2f;
                    return 0.5f * (v * v * ((backInOut + 1f) * v + backInOut) + 2f);
                }
            default:
                return u;
        }
    }
}
