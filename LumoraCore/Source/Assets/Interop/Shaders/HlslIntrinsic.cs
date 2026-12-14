// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Shaders;

internal enum IntrinsicArgs
{
    // every argument brought to one float type
    Float,
    // the same but whole numbers stay whole when every argument is one
    Numeric,
    // argument rules of its own, the writer handles it by name
    Special,
}

internal enum IntrinsicReturn
{
    Same,
    Scalar,
    Bool,
    BoolScalar,
    Vec3,
    Vec4,
    Void,
    Special,
}

internal sealed class HlslIntrinsic
{
    public string Name = "";
    public string Glsl = "";
    public int MinArgs;
    public int MaxArgs;
    public IntrinsicArgs Args;
    public IntrinsicReturn Return;
    // fragment-only functions, a vertex use is a conversion failure
    public bool FragmentOnly;

    private static readonly Dictionary<string, HlslIntrinsic> Table = Build();

    public static HlslIntrinsic? Find(string name) => Table.TryGetValue(name, out var i) ? i : null;

    private static Dictionary<string, HlslIntrinsic> Build()
    {
        var t = new Dictionary<string, HlslIntrinsic>(StringComparer.Ordinal);
        void Add(string name, string glsl, int min, int max, IntrinsicArgs args, IntrinsicReturn ret, bool fragment = false)
            => t[name] = new HlslIntrinsic { Name = name, Glsl = glsl, MinArgs = min, MaxArgs = max, Args = args, Return = ret, FragmentOnly = fragment };

        foreach (var (name, glsl) in new[]
        {
            ("floor", "floor"), ("ceil", "ceil"), ("round", "round"), ("trunc", "trunc"), ("frac", "fract"), ("sin", "sin"), ("cos", "cos"),
            ("tan", "tan"), ("asin", "asin"), ("acos", "acos"), ("atan", "atan"), ("sinh", "sinh"), ("cosh", "cosh"), ("tanh", "tanh"),
            ("exp", "exp"), ("exp2", "exp2"), ("log", "log"), ("log2", "log2"), ("sqrt", "sqrt"), ("rsqrt", "inversesqrt"),
            ("radians", "radians"), ("degrees", "degrees"), ("normalize", "normalize"), ("log10", "log10"), ("rcp", "rcp"),
            ("saturate", "saturate"),
        })
            Add(name, glsl, 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same);

        Add("abs", "abs", 1, 1, IntrinsicArgs.Numeric, IntrinsicReturn.Same);
        Add("sign", "sign", 1, 1, IntrinsicArgs.Numeric, IntrinsicReturn.Same);
        Add("min", "min", 2, 2, IntrinsicArgs.Numeric, IntrinsicReturn.Same);
        Add("max", "max", 2, 2, IntrinsicArgs.Numeric, IntrinsicReturn.Same);
        Add("clamp", "clamp", 3, 3, IntrinsicArgs.Numeric, IntrinsicReturn.Same);
        Add("pow", "pow", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("atan2", "atan", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("fmod", "fmod", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("step", "step", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("lerp", "mix", 3, 3, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("smoothstep", "smoothstep", 3, 3, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("mad", "mad", 3, 3, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("fma", "fma", 3, 3, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("reflect", "reflect", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("refract", "refract", 3, 3, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("faceforward", "faceforward", 3, 3, IntrinsicArgs.Float, IntrinsicReturn.Same);
        Add("length", "length", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Scalar);
        Add("distance", "distance", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Scalar);
        Add("dot", "dot", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Scalar);
        Add("cross", "cross", 2, 2, IntrinsicArgs.Float, IntrinsicReturn.Vec3);
        Add("ddx", "dFdx", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("ddy", "dFdy", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("ddx_coarse", "dFdx", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("ddy_coarse", "dFdy", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("ddx_fine", "dFdx", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("ddy_fine", "dFdy", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("fwidth", "fwidth", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Same, fragment: true);
        Add("isnan", "isnan", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Bool);
        Add("isinf", "isinf", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Bool);
        Add("isfinite", "isfinite", 1, 1, IntrinsicArgs.Float, IntrinsicReturn.Bool);
        Add("any", "any", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.BoolScalar);
        Add("all", "all", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.BoolScalar);
        Add("transpose", "transpose", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("determinant", "determinant", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Scalar);
        Add("asfloat", "asfloat", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("asint", "asint", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("asuint", "asuint", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("countbits", "bitCount", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("firstbithigh", "findMSB", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("firstbitlow", "findLSB", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("reversebits", "bitfieldReverse", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("f16tof32", "f16tof32", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("f32tof16", "f32tof16", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("clip", "clip", 1, 1, IntrinsicArgs.Special, IntrinsicReturn.Void, fragment: true);
        Add("sincos", "sincos", 3, 3, IntrinsicArgs.Special, IntrinsicReturn.Void);
        Add("modf", "modf", 2, 2, IntrinsicArgs.Special, IntrinsicReturn.Special);
        Add("mul", "mul", 2, 2, IntrinsicArgs.Special, IntrinsicReturn.Special);

        foreach (var (name, min, max) in new[]
        {
            ("tex2D", 2, 4), ("tex2Dlod", 2, 2), ("tex2Dbias", 2, 2), ("tex2Dgrad", 4, 4), ("tex2Dproj", 2, 2), ("tex3D", 2, 4),
            ("tex3Dlod", 2, 2), ("tex3Dbias", 2, 2), ("texCUBE", 2, 4), ("texCUBElod", 2, 2), ("texCUBEbias", 2, 2), ("tex1D", 2, 2),
            ("tex2Dfetch", 2, 2), ("texCUBEgrad", 4, 4), ("tex3Dgrad", 4, 4), ("tex1Dlod", 2, 2),
        })
            Add(name, name, min, max, IntrinsicArgs.Special, IntrinsicReturn.Vec4);
        return t;
    }
}
