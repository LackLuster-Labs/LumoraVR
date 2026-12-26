// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal static class ShaderPropertyLanes
{
    public static bool IsLaneType(Type type)
        => type == typeof(float) || type == typeof(float2) || type == typeof(float3) || type == typeof(float4)
            || type == typeof(color) || type == typeof(colorHDR) || type == typeof(int) || type == typeof(bool)
            || type == typeof(int2) || type == typeof(int3) || type == typeof(int4) || type == typeof(uint)
            || type == typeof(bool2) || type == typeof(bool3) || type == typeof(bool4) || type == typeof(float2x2);

    public static bool IsColor(Type type) => type == typeof(color) || type == typeof(colorHDR);

    // exact type match only, same as a field is only its own type. an array has no single value to be
    public static bool Fits(Type type, ShaderUniformParam param) => param.ArraySize.Value <= 0 && Matches(type, param);

    // an array takes a list of what one of its entries would be on its own, each entry its own float4
    public static bool FitsEntries(Type entry, ShaderUniformParam param) => param.ArraySize.Value > 0 && Matches(entry, param);

    // the entry type of a list an array takes, null for anything else
    public static Type? EntryOf(Type type)
        => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ScriptList<>) && IsLaneType(type.GetGenericArguments()[0])
            ? type.GetGenericArguments()[0]
            : null;

    private static bool Matches(Type type, ShaderUniformParam param) => param.Type.Value switch
    {
        ShaderUniformType.Float => type == typeof(float),
        ShaderUniformType.Vec2 => type == typeof(float2),
        ShaderUniformType.Vec3 => type == typeof(float3) || (param.IsColor.Value && IsColor(type)),
        ShaderUniformType.Vec4 => type == typeof(float4) || IsColor(type),
        ShaderUniformType.Int => type == typeof(int),
        ShaderUniformType.Bool => type == typeof(bool),
        ShaderUniformType.Int2 or ShaderUniformType.UInt2 => type == typeof(int2),
        ShaderUniformType.Int3 or ShaderUniformType.UInt3 => type == typeof(int3),
        ShaderUniformType.Int4 or ShaderUniformType.UInt4 => type == typeof(int4),
        ShaderUniformType.UInt => type == typeof(uint),
        ShaderUniformType.Bool2 => type == typeof(bool2),
        ShaderUniformType.Bool3 => type == typeof(bool3),
        ShaderUniformType.Bool4 => type == typeof(bool4),
        ShaderUniformType.Mat2 => type == typeof(float2x2),
        _ => false,
    };

    public static Type? Natural(ShaderUniformParam param) => param.ArraySize.Value > 0 ? null : param.Type.Value switch
    {
        ShaderUniformType.Float => typeof(float),
        ShaderUniformType.Vec2 => typeof(float2),
        ShaderUniformType.Vec3 => param.IsColor.Value ? typeof(colorHDR) : typeof(float3),
        ShaderUniformType.Vec4 => param.IsColor.Value ? typeof(colorHDR) : typeof(float4),
        ShaderUniformType.Int => typeof(int),
        ShaderUniformType.Bool => typeof(bool),
        ShaderUniformType.Int2 or ShaderUniformType.UInt2 => typeof(int2),
        ShaderUniformType.Int3 or ShaderUniformType.UInt3 => typeof(int3),
        ShaderUniformType.Int4 or ShaderUniformType.UInt4 => typeof(int4),
        ShaderUniformType.UInt => typeof(uint),
        ShaderUniformType.Bool2 => typeof(bool2),
        ShaderUniformType.Bool3 => typeof(bool3),
        ShaderUniformType.Bool4 => typeof(bool4),
        ShaderUniformType.Mat2 => typeof(float2x2),
        _ => null,
    };

    public static T Read<T>(float4 v, bool threeNumbers)
    {
        if (typeof(T) == typeof(float))
            return (T)(object)v.x;
        if (typeof(T) == typeof(float2))
            return (T)(object)new float2(v.x, v.y);
        if (typeof(T) == typeof(float3))
            return (T)(object)new float3(v.x, v.y, v.z);
        if (typeof(T) == typeof(float4))
            return (T)(object)v;
        if (typeof(T) == typeof(colorHDR))
            return (T)(object)new colorHDR(v.x, v.y, v.z, threeNumbers ? 1f : v.w);
        if (typeof(T) == typeof(color))
            return (T)(object)new color(v.x, v.y, v.z, threeNumbers ? 1f : v.w);
        if (typeof(T) == typeof(int))
            return (T)(object)(float.IsFinite(v.x) ? (int)System.Math.Clamp(MathF.Round(v.x), int.MinValue, int.MaxValue) : 0);
        if (typeof(T) == typeof(bool))
            return (T)(object)(v.x >= 0.5f);
        if (typeof(T) == typeof(int2))
            return (T)(object)new int2(Whole(v.x), Whole(v.y));
        if (typeof(T) == typeof(int3))
            return (T)(object)new int3(Whole(v.x), Whole(v.y), Whole(v.z));
        if (typeof(T) == typeof(int4))
            return (T)(object)new int4(Whole(v.x), Whole(v.y), Whole(v.z), Whole(v.w));
        if (typeof(T) == typeof(uint))
            return (T)(object)(float.IsFinite(v.x) ? (uint)System.Math.Clamp(MathF.Round(v.x), 0f, uint.MaxValue) : 0u);
        if (typeof(T) == typeof(bool2))
            return (T)(object)new bool2(v.x >= 0.5f, v.y >= 0.5f);
        if (typeof(T) == typeof(bool3))
            return (T)(object)new bool3(v.x >= 0.5f, v.y >= 0.5f, v.z >= 0.5f);
        if (typeof(T) == typeof(bool4))
            return (T)(object)new bool4(v.x >= 0.5f, v.y >= 0.5f, v.z >= 0.5f, v.w >= 0.5f);
        // a mat2 keeps its first column in x y and its second in z w
        if (typeof(T) == typeof(float2x2))
            return (T)(object)new float2x2(new float2(v.x, v.y), new float2(v.z, v.w));
        return default!;
    }

    private static int Whole(float value)
        => float.IsFinite(value) ? (int)System.Math.Clamp(MathF.Round(value), int.MinValue, int.MaxValue) : 0;

    public static float4 Write<T>(float4 v, T value, bool threeNumbers)
    {
        switch (value)
        {
            case float f:
                v.x = f;
                break;
            case float2 f2:
                v.x = f2.x;
                v.y = f2.y;
                break;
            case float3 f3:
                v.x = f3.x;
                v.y = f3.y;
                v.z = f3.z;
                break;
            case float4 f4:
                v = f4;
                break;
            case colorHDR hdr:
                v.x = hdr.r;
                v.y = hdr.g;
                v.z = hdr.b;
                if (!threeNumbers)
                    v.w = hdr.a;
                break;
            case color c:
                v.x = c.r;
                v.y = c.g;
                v.z = c.b;
                if (!threeNumbers)
                    v.w = c.a;
                break;
            case int i:
                v.x = i;
                break;
            case bool b:
                v.x = b ? 1f : 0f;
                break;
            case int2 i2:
                v.x = i2.x;
                v.y = i2.y;
                break;
            case int3 i3:
                v.x = i3.x;
                v.y = i3.y;
                v.z = i3.z;
                break;
            case int4 i4:
                v = new float4(i4.x, i4.y, i4.z, i4.w);
                break;
            case uint u:
                v.x = u;
                break;
            case bool2 b2:
                v.x = b2.x ? 1f : 0f;
                v.y = b2.y ? 1f : 0f;
                break;
            case bool3 b3:
                v.x = b3.x ? 1f : 0f;
                v.y = b3.y ? 1f : 0f;
                v.z = b3.z ? 1f : 0f;
                break;
            case bool4 b4:
                v = new float4(b4.x ? 1f : 0f, b4.y ? 1f : 0f, b4.z ? 1f : 0f, b4.w ? 1f : 0f);
                break;
            case float2x2 m2:
                v = new float4(m2.c0.x, m2.c0.y, m2.c1.x, m2.c1.y);
                break;
        }
        return v;
    }

    public static bool IsThreeNumbers(ShaderUniformParam param) => param.Type.Value == ShaderUniformType.Vec3;
}
