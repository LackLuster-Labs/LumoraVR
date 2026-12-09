// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Lumora.Core.Math;

namespace Lumora.Core.Persistence;

// RefIDs code raw here, remapping is the save/load controls job
public static class DataTreeCoder
{
    private static readonly Dictionary<Type, Func<object, DataTreeNode>> Encoders = new();
    private static readonly Dictionary<Type, Func<DataTreeNode, object>> Decoders = new();

    static DataTreeCoder()
    {
        RegConvertible<bool>();
        RegConvertible<byte>();
        RegConvertible<sbyte>();
        RegConvertible<short>();
        RegConvertible<ushort>();
        RegConvertible<int>();
        RegConvertible<uint>();
        RegConvertible<long>();
        RegConvertible<ulong>();
        RegConvertible<float>();
        RegConvertible<double>();
        RegConvertible<decimal>();
        RegConvertible<char>();
        RegConvertible<string>();
        RegConvertible<DateTime>();

        Reg(v => new DataTreeValue(((TimeSpan)v).Ticks), n => new TimeSpan(((DataTreeValue)n).Extract<long>()));
        Reg(v => new DataTreeValue(((Guid)v).ToString()), n => Guid.Parse(((DataTreeValue)n).Extract<string>()!));
        Reg(v => new DataTreeValue((float)(Half)v), n => (Half)((DataTreeValue)n).Extract<float>());
        Reg(v => new DataTreeValue((Uri?)v), n => ((DataTreeValue)n).ExtractUrl()!);
        Reg(v => new DataTreeValue(((RefID)v).RawValue), n => new RefID(((DataTreeValue)n).Extract<ulong>()));

        Reg(v => Components(((float2)v).x, ((float2)v).y),
            n => { var l = List(n); return new float2(F(l, 0), F(l, 1)); });
        Reg(v => Components(((float3)v).x, ((float3)v).y, ((float3)v).z),
            n => { var l = List(n); return new float3(F(l, 0), F(l, 1), F(l, 2)); });
        Reg(v => Components(((float4)v).x, ((float4)v).y, ((float4)v).z, ((float4)v).w),
            n => { var l = List(n); return new float4(F(l, 0), F(l, 1), F(l, 2), F(l, 3)); });
        Reg(v => Components(((floatQ)v).x, ((floatQ)v).y, ((floatQ)v).z, ((floatQ)v).w),
            n => { var l = List(n); return new floatQ(F(l, 0), F(l, 1), F(l, 2), F(l, 3)); });
        Reg(v => Components(((color)v).r, ((color)v).g, ((color)v).b, ((color)v).a),
            n => { var l = List(n); return new color(F(l, 0), F(l, 1), F(l, 2), F(l, 3)); });
        Reg(v => Components(((colorHDR)v).r, ((colorHDR)v).g, ((colorHDR)v).b, ((colorHDR)v).a),
            n => { var l = List(n); return new colorHDR(F(l, 0), F(l, 1), F(l, 2), F(l, 3)); });

        // wire-encodable and save-encodable have to be the same set, SyncField<T>.Save fucking THROWS on a type it
        // cant encode -xlinka
        Reg(v => Components(((BoundingBox)v).Min.x, ((BoundingBox)v).Min.y, ((BoundingBox)v).Min.z,
                            ((BoundingBox)v).Max.x, ((BoundingBox)v).Max.y, ((BoundingBox)v).Max.z),
            n =>
            {
                var l = List(n);
                return new BoundingBox(
                    new float3(F(l, 0), F(l, 1), F(l, 2)),
                    new float3(F(l, 3), F(l, 4), F(l, 5)));
            });

        Reg(v => Components(((int4)v).x, ((int4)v).y, ((int4)v).z, ((int4)v).w),
            n => { var l = List(n); return new int4(I(l, 0), I(l, 1), I(l, 2), I(l, 3)); });

        // the rest of the math types, same set as SyncCoder. without a save coder Rect comes back empty from every
        // save, the UI material clip rect, and the others cant be a value components type at all -xlinka
        Reg(v => Components(((int2)v).x, ((int2)v).y),
            n => { var l = List(n); return new int2(I(l, 0), I(l, 1)); });
        Reg(v => Components(((int3)v).x, ((int3)v).y, ((int3)v).z),
            n => { var l = List(n); return new int3(I(l, 0), I(l, 1), I(l, 2)); });
        Reg(v => Bools(((bool2)v).x, ((bool2)v).y),
            n => { var l = List(n); return new bool2(B(l, 0), B(l, 1)); });
        Reg(v => Bools(((bool3)v).x, ((bool3)v).y, ((bool3)v).z),
            n => { var l = List(n); return new bool3(B(l, 0), B(l, 1), B(l, 2)); });
        Reg(v => Bools(((bool4)v).x, ((bool4)v).y, ((bool4)v).z, ((bool4)v).w),
            n => { var l = List(n); return new bool4(B(l, 0), B(l, 1), B(l, 2), B(l, 3)); });
        Reg(v => Components(((Rect)v).x, ((Rect)v).y, ((Rect)v).width, ((Rect)v).height),
            n => { var l = List(n); return new Rect(F(l, 0), F(l, 1), F(l, 2), F(l, 3)); });
        Reg(v => { var m = (float2x2)v; return Components(m.c0.x, m.c0.y, m.c1.x, m.c1.y); },
            n => { var l = List(n); return new float2x2(new float2(F(l, 0), F(l, 1)), new float2(F(l, 2), F(l, 3))); });
        // nine RGB coefficients in order, three floats each
        Reg(v =>
            {
                var sh = (SphericalHarmonicsL2)v;
                var parts = new float[SphericalHarmonicsL2.Count * 3];
                for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
                {
                    parts[i * 3] = sh[i].x;
                    parts[i * 3 + 1] = sh[i].y;
                    parts[i * 3 + 2] = sh[i].z;
                }
                return Components(parts);
            },
            n =>
            {
                var l = List(n);
                var sh = default(SphericalHarmonicsL2);
                for (int i = 0; i < SphericalHarmonicsL2.Count && i * 3 + 2 < l.Count; i++)
                    sh[i] = new float3(F(l, i * 3), F(l, i * 3 + 1), F(l, i * 3 + 2));
                return sh;
            });

        Reg(v =>
            {
                var m = (float3x3)v;
                return Components(m.c0.x, m.c0.y, m.c0.z, m.c1.x, m.c1.y, m.c1.z, m.c2.x, m.c2.y, m.c2.z);
            },
            n =>
            {
                var l = List(n);
                return new float3x3(
                    new float3(F(l, 0), F(l, 1), F(l, 2)),
                    new float3(F(l, 3), F(l, 4), F(l, 5)),
                    new float3(F(l, 6), F(l, 7), F(l, 8)));
            });

        Reg(v =>
            {
                var m = (float4x4)v;
                return Components(m.c0.x, m.c0.y, m.c0.z, m.c0.w, m.c1.x, m.c1.y, m.c1.z, m.c1.w,
                    m.c2.x, m.c2.y, m.c2.z, m.c2.w, m.c3.x, m.c3.y, m.c3.z, m.c3.w);
            },
            n =>
            {
                var l = List(n);
                return new float4x4(
                    new float4(F(l, 0), F(l, 1), F(l, 2), F(l, 3)),
                    new float4(F(l, 4), F(l, 5), F(l, 6), F(l, 7)),
                    new float4(F(l, 8), F(l, 9), F(l, 10), F(l, 11)),
                    new float4(F(l, 12), F(l, 13), F(l, 14), F(l, 15)));
            });
    }

    private static int I(DataTreeList list, int index)
        => index < list.Count ? ((DataTreeValue)list[index]).Extract<int>() : 0;

    private static bool B(DataTreeList list, int index)
        => index < list.Count && ((DataTreeValue)list[index]).Extract<bool>();

    private static DataTreeList Bools(params bool[] components)
    {
        var list = new DataTreeList();
        foreach (var c in components)
            list.Add(new DataTreeValue(c));
        return list;
    }

    // nullable saves as its value or a null leaf so it round-trips either way. an older save with no entry for the
    // field keeps the default
    public static bool IsSupported(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum || Encoders.ContainsKey(type) || ScriptValueLanes.Holds(type);
    }

    public static DataTreeNode Encode<T>(T value) => Encode(typeof(T), value);

    public static DataTreeNode Encode(Type type, object? value)
    {
        if (value == null)
            return new DataTreeValue((IConvertible?)null);
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum)
            return new DataTreeValue(value.ToString());
        if (Encoders.TryGetValue(type, out var encode))
            return encode(value);
        if (ScriptValueLanes.Holds(type))
            return Lanes(ScriptValueLanes.Lanes(type, value));
        throw new NotSupportedException($"DataTreeCoder: no encoder for '{type}'");
    }

    public static T Decode<T>(DataTreeNode node) => (T)Decode(typeof(T), node)!;

    public static object? Decode(Type type, DataTreeNode node)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            if (node is DataTreeValue { IsNull: true })
                return null;
            type = inner;
        }
        if (type.IsEnum)
            return ParseEnum(type, ((DataTreeValue)node).Extract<string>());
        if (Decoders.TryGetValue(type, out var decode))
            return decode(node);
        if (ScriptValueLanes.Holds(type))
            return ScriptValueLanes.Value(type, Lanes(List(node), ScriptValueLanes.LaneCount(type)));
        throw new NotSupportedException($"DataTreeCoder: no decoder for '{type}'");
    }

    // a renamed enum value keeps its old spelling in [OldName] so saves and packages written with it still read
    // throws like Enum.Parse when neither name fits -xlinka
    public static object ParseEnum(Type type, string text)
        => TryParseEnum(type, text, false, out var value) ? value! : Enum.Parse(type, text);

    public static bool TryParseEnum(Type type, string? text, bool ignoreCase, out object? value)
    {
        if (Enum.TryParse(type, text, ignoreCase, out value))
            return true;
        value = null;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Split(',');
        if (parts.Length == 1)
            return TryOldEnumName(type, text.Trim(), ignoreCase, out value);
        if (!type.IsDefined(typeof(FlagsAttribute), false))
            return false;
        long bits = 0;
        foreach (var part in parts)
        {
            var name = part.Trim();
            if (!Enum.TryParse(type, name, ignoreCase, out var one) && !TryOldEnumName(type, name, ignoreCase, out one))
                return false;
            bits |= Convert.ToInt64(one);
        }
        value = Enum.ToObject(type, bits);
        return true;
    }

    private static bool TryOldEnumName(Type type, string name, bool ignoreCase, out object? value)
    {
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetCustomAttribute<OldNameAttribute>() is not { } old)
                continue;
            foreach (var oldName in old.OldNames)
            {
                if (string.Equals(oldName, name, comparison))
                {
                    value = field.GetValue(null);
                    return value != null;
                }
            }
        }
        value = null;
        return false;
    }

    private static void RegConvertible<T>() where T : IConvertible
    {
        Encoders[typeof(T)] = o => new DataTreeValue((IConvertible)o);
        Decoders[typeof(T)] = n => ((DataTreeValue)n).Extract<T>()!;
    }

    private static void Reg<T>(Func<object, DataTreeNode> encode, Func<DataTreeNode, T> decode)
    {
        Encoders[typeof(T)] = encode;
        Decoders[typeof(T)] = n => decode(n)!;
    }

    private static DataTreeList Components(params float[] components)
    {
        var list = new DataTreeList();
        foreach (var c in components)
            list.Add(new DataTreeValue(c));
        return list;
    }

    // not the float overload, 24 bit mantissa means values past about 16.7 million come back off by bloody one -xlinka
    private static DataTreeList Components(params int[] components)
    {
        var list = new DataTreeList();
        foreach (var c in components)
            list.Add(new DataTreeValue(c));
        return list;
    }

    private static DataTreeList Lanes(ulong[] lanes)
    {
        var list = new DataTreeList();
        foreach (var lane in lanes)
            list.Add(new DataTreeValue(lane));
        return list;
    }

    private static ulong[] Lanes(DataTreeList list, int count)
    {
        var lanes = new ulong[count];
        for (int i = 0; i < count && i < list.Count; i++)
            lanes[i] = ((DataTreeValue)list[i]).Extract<ulong>();
        return lanes;
    }

    private static DataTreeList List(DataTreeNode node) => (DataTreeList)node;
    private static float F(DataTreeList list, int index) => ((DataTreeValue)list[index]).Extract<float>();
}
