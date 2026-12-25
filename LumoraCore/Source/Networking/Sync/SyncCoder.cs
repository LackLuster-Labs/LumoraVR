// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Input;
using Lumora.Core.Persistence;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Sync;

public static class SyncCoder
{
    private static readonly Dictionary<Type, Action<BinaryWriter, object>> Encoders = new()
    {
        [typeof(bool)] = (w, v) => w.Write((bool)v),
        [typeof(byte)] = (w, v) => w.Write((byte)v),
        [typeof(sbyte)] = (w, v) => w.Write((sbyte)v),
        [typeof(short)] = (w, v) => w.Write((short)v),
        [typeof(ushort)] = (w, v) => w.Write((ushort)v),
        [typeof(int)] = (w, v) => w.Write((int)v),
        [typeof(uint)] = (w, v) => w.Write((uint)v),
        [typeof(long)] = (w, v) => w.Write((long)v),
        [typeof(ulong)] = (w, v) => w.Write((ulong)v),
        [typeof(float)] = (w, v) => w.Write((float)v),
        [typeof(double)] = (w, v) => w.Write((double)v),
        [typeof(string)] = (w, v) => w.Write((string)v ?? string.Empty),
        // OriginalString NOT ToString. ToString lowercases the fucking host and a local:// machine id is
        // case-sensitive
        // so the owner of a client-imported asset is never found -xlinka
        [typeof(Uri)] = (w, v) => w.Write(((Uri)v)?.OriginalString ?? string.Empty),
        [typeof(float2)] = (w, v) => { var f = (float2)v; w.Write(f.x); w.Write(f.y); },
        [typeof(float3)] = (w, v) => { var f = (float3)v; w.Write(f.x); w.Write(f.y); w.Write(f.z); },
        [typeof(float4)] = (w, v) => { var f = (float4)v; w.Write(f.x); w.Write(f.y); w.Write(f.z); w.Write(f.w); },
        [typeof(int4)] = (w, v) => { var i = (int4)v; w.Write(i.x); w.Write(i.y); w.Write(i.z); w.Write(i.w); },
        // same set as DataTreeCoder, a type has to both replicate and save or neither -xlinka
        [typeof(int2)] = (w, v) => { var i = (int2)v; w.Write(i.x); w.Write(i.y); },
        [typeof(int3)] = (w, v) => { var i = (int3)v; w.Write(i.x); w.Write(i.y); w.Write(i.z); },
        [typeof(bool2)] = (w, v) => { var b = (bool2)v; w.Write(b.x); w.Write(b.y); },
        [typeof(bool3)] = (w, v) => { var b = (bool3)v; w.Write(b.x); w.Write(b.y); w.Write(b.z); },
        [typeof(bool4)] = (w, v) => { var b = (bool4)v; w.Write(b.x); w.Write(b.y); w.Write(b.z); w.Write(b.w); },
        [typeof(float2x2)] = (w, v) => { var m = (float2x2)v; w.Write(m.c0.x); w.Write(m.c0.y); w.Write(m.c1.x); w.Write(m.c1.y); },
        [typeof(SphericalHarmonicsL2)] = (w, v) => EncodeHarmonics(w, (SphericalHarmonicsL2)v),
        [typeof(char)] = (w, v) => w.Write((ushort)(char)v),
        [typeof(decimal)] = (w, v) => w.Write((decimal)v),
        [typeof(DateTime)] = (w, v) => w.Write(((DateTime)v).ToBinary()),
        [typeof(TimeSpan)] = (w, v) => w.Write(((TimeSpan)v).Ticks),
        [typeof(Guid)] = (w, v) => w.Write(((Guid)v).ToByteArray()),
        [typeof(Half)] = (w, v) => w.Write((Half)v),
        [typeof(floatQ)] = (w, v) => { var q = (floatQ)v; w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); },
        [typeof(color)] = (w, v) => { var c = (color)v; w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); },
        [typeof(colorHDR)] = (w, v) => { var c = (colorHDR)v; w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); },
        [typeof(RefID)] = (w, v) => w.Write((ulong)(RefID)v),
        [typeof(WorldDelegate)] = (w, v) => EncodeWorldDelegate(w, (WorldDelegate)v),
        [typeof(BoundingBox)] = (w, v) => EncodeBoundingBox(w, (BoundingBox)v),
        // without an entry these go out as an empty marker and every joiner reads the default
        // zero UV rect on every UI image and material, no rest pose on a skeleton builder, no forward axis on a
        // humanoid rig, a right mess -xlinka
        [typeof(Rect)] = (w, v) => { var r = (Rect)v; w.Write(r.x); w.Write(r.y); w.Write(r.width); w.Write(r.height); },
        [typeof(float4x4)] = (w, v) => EncodeMatrix(w, (float4x4)v),
        [typeof(float3x3)] = (w, v) => EncodeMatrix3(w, (float3x3)v),
        [typeof(float3?)] = (w, v) => EncodeNullableFloat3(w, (float3?)v),
        [typeof(colorHDR?)] = (w, v) => EncodeNullableColorHDR(w, (colorHDR?)v),
        [typeof(BodyNode)] = (w, v) => w.Write((int)(BodyNode)v),
        [typeof(BodyNode?)] = (w, v) => EncodeNullableBodyNode(w, (BodyNode?)v),
        [typeof(float?)] = (w, v) => EncodeNullableFloat(w, (float?)v),
        [typeof(int?)] = (w, v) => EncodeNullableInt(w, (int?)v),
        [typeof(Components.BloomBlend?)] = (w, v) => EncodeNullableBloomBlend(w, (Components.BloomBlend?)v),
        [typeof(bool?)] = (w, v) => EncodeNullableBool(w, (bool?)v),
        [typeof(float2?)] = (w, v) => EncodeNullableFloat2(w, (float2?)v),
        [typeof(object)] = (w, v) => EncodeObject(w, v),
    };

    private static readonly Dictionary<Type, Func<BinaryReader, object>> Decoders = new()
    {
        [typeof(bool)] = r => r.ReadBoolean(),
        [typeof(byte)] = r => r.ReadByte(),
        [typeof(sbyte)] = r => r.ReadSByte(),
        [typeof(short)] = r => r.ReadInt16(),
        [typeof(ushort)] = r => r.ReadUInt16(),
        [typeof(int)] = r => r.ReadInt32(),
        [typeof(uint)] = r => r.ReadUInt32(),
        [typeof(long)] = r => r.ReadInt64(),
        [typeof(ulong)] = r => r.ReadUInt64(),
        [typeof(float)] = r => r.ReadSingle(),
        [typeof(double)] = r => r.ReadDouble(),
        [typeof(string)] = r => r.ReadString(),
        [typeof(Uri)] = r =>
        {
            // bound before alloc, TryCreate so a malformed peer URI returns null. the outer Decode<T> catch reads a
            // bool
            // which desyncs a Uri cos the wire format is length-prefixed text with no marker
            var s = r.ReadBoundedString(NetworkLimits.MaxAssetUriBytes);
            if (string.IsNullOrEmpty(s)) return null!;
            return Uri.TryCreate(s, UriKind.RelativeOrAbsolute, out var u) ? u : null!;
        },
        [typeof(float2)] = r => new float2(r.ReadSingle(), r.ReadSingle()),
        [typeof(float3)] = r => new float3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        [typeof(float4)] = r => new float4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        [typeof(int4)] = r => new int4(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
        [typeof(int2)] = r => new int2(r.ReadInt32(), r.ReadInt32()),
        [typeof(int3)] = r => new int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
        [typeof(bool2)] = r => new bool2(r.ReadBoolean(), r.ReadBoolean()),
        [typeof(bool3)] = r => new bool3(r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean()),
        [typeof(bool4)] = r => new bool4(r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean()),
        [typeof(float2x2)] = r => new float2x2(new float2(r.ReadSingle(), r.ReadSingle()), new float2(r.ReadSingle(), r.ReadSingle())),
        [typeof(SphericalHarmonicsL2)] = r => DecodeHarmonics(r),
        [typeof(char)] = r => (char)r.ReadUInt16(),
        [typeof(decimal)] = r => r.ReadDecimal(),
        [typeof(DateTime)] = r => DateTime.FromBinary(r.ReadInt64()),
        [typeof(TimeSpan)] = r => new TimeSpan(r.ReadInt64()),
        [typeof(Guid)] = r => new Guid(r.ReadBytes(16)),
        [typeof(Half)] = r => r.ReadHalf(),
        [typeof(floatQ)] = r => new floatQ(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        [typeof(color)] = r => new color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        [typeof(colorHDR)] = r => new colorHDR(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        [typeof(RefID)] = r => new RefID(r.ReadUInt64()),
        [typeof(WorldDelegate)] = r => DecodeWorldDelegate(r),
        [typeof(BoundingBox)] = r => DecodeBoundingBox(r),
        [typeof(Rect)] = r => new Rect(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        [typeof(float4x4)] = r => DecodeMatrix(r),
        [typeof(float3x3)] = r => DecodeMatrix3(r),
        [typeof(float3?)] = r => DecodeNullableFloat3(r)!,
        [typeof(colorHDR?)] = r => DecodeNullableColorHDR(r)!,
        [typeof(BodyNode)] = r => (BodyNode)r.ReadInt32(),
        [typeof(BodyNode?)] = r => DecodeNullableBodyNode(r)!,
        [typeof(float?)] = r => DecodeNullableFloat(r)!,
        [typeof(int?)] = r => DecodeNullableInt(r)!,
        [typeof(Components.BloomBlend?)] = r => DecodeNullableBloomBlend(r)!,
        [typeof(bool?)] = r => DecodeNullableBool(r)!,
        [typeof(float2?)] = r => DecodeNullableFloat2(r)!,
        [typeof(object)] = r => DecodeObject(r),
    };

    private static readonly Dictionary<Type, object> Defaults = new()
    {
        [typeof(bool)] = false,
        [typeof(byte)] = (byte)0,
        [typeof(sbyte)] = (sbyte)0,
        [typeof(short)] = (short)0,
        [typeof(ushort)] = (ushort)0,
        [typeof(int)] = 0,
        [typeof(uint)] = 0u,
        [typeof(long)] = 0L,
        [typeof(ulong)] = 0UL,
        [typeof(float)] = 0f,
        [typeof(double)] = 0d,
        [typeof(string)] = string.Empty,
        [typeof(Uri)] = null!,
        [typeof(float2)] = new float2(0, 0),
        [typeof(float3)] = new float3(0, 0, 0),
        [typeof(float4)] = new float4(0, 0, 0, 0),
        [typeof(int4)] = new int4(0, 0, 0, 0),
        [typeof(int2)] = new int2(0, 0),
        [typeof(int3)] = new int3(0, 0, 0),
        [typeof(floatQ)] = floatQ.Identity,
        [typeof(color)] = new color(1f, 1f, 1f, 1f),
        [typeof(colorHDR)] = new colorHDR(1f, 1f, 1f, 1f),
        [typeof(RefID)] = RefID.Null,
        [typeof(WorldDelegate)] = default(WorldDelegate),
        [typeof(BoundingBox)] = new BoundingBox(),
        [typeof(float3x3)] = float3x3.Identity,
        [typeof(BodyNode)] = BodyNode.NONE,
        [typeof(BodyNode?)] = null!,
        [typeof(float?)] = null!,
        [typeof(colorHDR?)] = null!,
        [typeof(Components.BloomBlend?)] = null!,
        [typeof(bool?)] = null!,
        [typeof(float2?)] = null!,
        [typeof(object)] = null!,
    };

    // avoids a box per bone per pose on the sync threads. each case writes exactly what its table entry does -xlinka
    private static class Int32Enum<T>
    {
        public static readonly bool Is = typeof(T).IsEnum && Enum.GetUnderlyingType(typeof(T)) == typeof(int);
    }

    private static bool TryEncodeDirect<T>(BinaryWriter w, ref T value)
    {
        if (!typeof(T).IsValueType)
            return false;
        if (typeof(T) == typeof(float)) { w.Write(Unsafe.As<T, float>(ref value)); return true; }
        if (typeof(T) == typeof(bool)) { w.Write(Unsafe.As<T, bool>(ref value)); return true; }
        if (typeof(T) == typeof(int)) { w.Write(Unsafe.As<T, int>(ref value)); return true; }
        if (typeof(T) == typeof(uint)) { w.Write(Unsafe.As<T, uint>(ref value)); return true; }
        if (typeof(T) == typeof(long)) { w.Write(Unsafe.As<T, long>(ref value)); return true; }
        if (typeof(T) == typeof(ulong)) { w.Write(Unsafe.As<T, ulong>(ref value)); return true; }
        if (typeof(T) == typeof(double)) { w.Write(Unsafe.As<T, double>(ref value)); return true; }
        if (typeof(T) == typeof(byte)) { w.Write(Unsafe.As<T, byte>(ref value)); return true; }
        if (typeof(T) == typeof(float2)) { var f = Unsafe.As<T, float2>(ref value); w.Write(f.x); w.Write(f.y); return true; }
        if (typeof(T) == typeof(float3)) { var f = Unsafe.As<T, float3>(ref value); w.Write(f.x); w.Write(f.y); w.Write(f.z); return true; }
        if (typeof(T) == typeof(float4)) { var f = Unsafe.As<T, float4>(ref value); w.Write(f.x); w.Write(f.y); w.Write(f.z); w.Write(f.w); return true; }
        if (typeof(T) == typeof(floatQ)) { var q = Unsafe.As<T, floatQ>(ref value); w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); return true; }
        if (typeof(T) == typeof(color)) { var c = Unsafe.As<T, color>(ref value); w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); return true; }
        if (typeof(T) == typeof(colorHDR)) { var c = Unsafe.As<T, colorHDR>(ref value); w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); return true; }
        if (typeof(T) == typeof(RefID)) { w.Write((ulong)Unsafe.As<T, RefID>(ref value)); return true; }
        if (Int32Enum<T>.Is) { w.Write(Unsafe.As<T, int>(ref value)); return true; }
        return false;
    }

    private static bool TryDecodeDirect<T>(BinaryReader r, out T value)
    {
        value = default!;
        if (!typeof(T).IsValueType)
            return false;
        if (typeof(T) == typeof(float)) { float v = r.ReadSingle(); value = Unsafe.As<float, T>(ref v); return true; }
        if (typeof(T) == typeof(bool)) { bool v = r.ReadBoolean(); value = Unsafe.As<bool, T>(ref v); return true; }
        if (typeof(T) == typeof(int)) { int v = r.ReadInt32(); value = Unsafe.As<int, T>(ref v); return true; }
        if (typeof(T) == typeof(uint)) { uint v = r.ReadUInt32(); value = Unsafe.As<uint, T>(ref v); return true; }
        if (typeof(T) == typeof(long)) { long v = r.ReadInt64(); value = Unsafe.As<long, T>(ref v); return true; }
        if (typeof(T) == typeof(ulong)) { ulong v = r.ReadUInt64(); value = Unsafe.As<ulong, T>(ref v); return true; }
        if (typeof(T) == typeof(double)) { double v = r.ReadDouble(); value = Unsafe.As<double, T>(ref v); return true; }
        if (typeof(T) == typeof(byte)) { byte v = r.ReadByte(); value = Unsafe.As<byte, T>(ref v); return true; }
        if (typeof(T) == typeof(float2)) { var v = new float2(r.ReadSingle(), r.ReadSingle()); value = Unsafe.As<float2, T>(ref v); return true; }
        if (typeof(T) == typeof(float3)) { var v = new float3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); value = Unsafe.As<float3, T>(ref v); return true; }
        if (typeof(T) == typeof(float4)) { var v = new float4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); value = Unsafe.As<float4, T>(ref v); return true; }
        if (typeof(T) == typeof(floatQ)) { var v = new floatQ(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); value = Unsafe.As<floatQ, T>(ref v); return true; }
        if (typeof(T) == typeof(color)) { var v = new color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); value = Unsafe.As<color, T>(ref v); return true; }
        if (typeof(T) == typeof(colorHDR)) { var v = new colorHDR(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); value = Unsafe.As<colorHDR, T>(ref v); return true; }
        if (typeof(T) == typeof(RefID)) { var v = new RefID(r.ReadUInt64()); value = Unsafe.As<RefID, T>(ref v); return true; }
        if (Int32Enum<T>.Is) { int v = r.ReadInt32(); value = Unsafe.As<int, T>(ref v); return true; }
        return false;
    }

    public static void Encode<T>(BinaryWriter writer, T value)
    {
        var type = typeof(T);

        try
        {
            if (TryEncodeDirect(writer, ref value))
                return;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SyncCoder: Failed to encode {type}: {ex.Message}");
            EncodeObject(writer, null!);
            return;
        }

        if (Encoders.TryGetValue(type, out var encoder))
        {
            try
            {
                encoder(writer, value!);
            }
            catch (Exception ex)
            {
                // don't crash the encode, write a null marker
                LumoraLogger.Warn($"SyncCoder: Failed to encode {type}: {ex.Message}");
                EncodeObject(writer, null!);
            }
            return;
        }

        if (type.IsEnum)
        {
            try
            {
                writer.Write(Convert.ToInt32(value));
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"SyncCoder: Failed to encode enum {type}: {ex.Message}");
                writer.Write(0); // Default enum value
            }
            return;
        }

        if (ScriptValueLanes.Holds(type))
        {
            foreach (var lane in ScriptValueLanes.Lanes(type, value))
                writer.Write(lane);
            return;
        }

        // unsupported type, no throw, write a null marker
        LumoraLogger.Warn($"SyncCoder: Type {type} not supported - using null encoding");
        EncodeObject(writer, null!);
    }

    public static T Decode<T>(BinaryReader reader)
    {
        var type = typeof(T);

        try
        {
            if (TryDecodeDirect(reader, out T direct))
                return direct;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SyncCoder: Failed to decode {type}: {ex.Message}");
            try { reader.ReadBoolean(); } catch { }
            return GetDefault<T>();
        }

        if (Decoders.TryGetValue(type, out var decoder))
        {
            try
            {
                return (T)decoder(reader);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"SyncCoder: Failed to decode {type}: {ex.Message}");
                // consume a null marker to keep the stream aligned
                try { reader.ReadBoolean(); } catch { }
                return GetDefault<T>();
            }
        }

        if (type.IsEnum)
        {
            try
            {
                return (T)Enum.ToObject(type, reader.ReadInt32());
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"SyncCoder: Failed to decode enum {type}: {ex.Message}");
                return GetDefault<T>();
            }
        }

        if (ScriptValueLanes.Holds(type))
        {
            var lanes = new ulong[ScriptValueLanes.LaneCount(type)];
            for (int i = 0; i < lanes.Length; i++)
                lanes[i] = reader.ReadUInt64();
            return (T)ScriptValueLanes.Value(type, lanes);
        }

        LumoraLogger.Warn($"SyncCoder: Type {type} not supported - using default value");
        // consume a null marker to keep the stream aligned
        try { reader.ReadBoolean(); } catch { }
        return GetDefault<T>();
    }

    public static T GetDefault<T>()
    {
        var type = typeof(T);

        if (Defaults.TryGetValue(type, out var defaultValue))
            return (T)defaultValue;

        if (type.IsEnum)
            return default!;

        if (type.IsValueType)
            return default!;

        return default!;
    }

    // no `a == null` check, it boxes struct values on every bloody write in unoptimized code. default comparer
    // handles null -xlinka
    public static bool Equals<T>(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);

    private static void EncodeWorldDelegate(BinaryWriter writer, WorldDelegate value)
    {
        writer.Write((ulong)value.Target);
        writer.Write(value.Method ?? string.Empty);
        bool hasType = value.Type != null;
        writer.Write(hasType);
        if (hasType)
        {
            writer.Write(value.Type!.AssemblyQualifiedName ?? string.Empty);
        }
    }

    private static WorldDelegate DecodeWorldDelegate(BinaryReader reader)
    {
        RefID target = new RefID(reader.ReadUInt64());
        string method = reader.ReadString();
        Type? type = null;
        if (reader.ReadBoolean())
        {
            string typeName = reader.ReadString();
            if (!string.IsNullOrEmpty(typeName))
            {
                type = Type.GetType(typeName);
            }
        }
        return new WorldDelegate(target, method, type!);
    }

    private static void EncodeBoundingBox(BinaryWriter writer, BoundingBox value)
    {
        writer.Write(value.Min.x);
        writer.Write(value.Min.y);
        writer.Write(value.Min.z);
        writer.Write(value.Max.x);
        writer.Write(value.Max.y);
        writer.Write(value.Max.z);
    }

    private static BoundingBox DecodeBoundingBox(BinaryReader reader)
    {
        float minX = reader.ReadSingle();
        float minY = reader.ReadSingle();
        float minZ = reader.ReadSingle();
        float maxX = reader.ReadSingle();
        float maxY = reader.ReadSingle();
        float maxZ = reader.ReadSingle();
        return new BoundingBox(new float3(minX, minY, minZ), new float3(maxX, maxY, maxZ));
    }

    private static void EncodeHarmonics(BinaryWriter writer, in SphericalHarmonicsL2 value)
    {
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
            WriteFloat3(writer, value[i]);
    }

    private static SphericalHarmonicsL2 DecodeHarmonics(BinaryReader reader)
    {
        var value = default(SphericalHarmonicsL2);
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
            value[i] = new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return value;
    }

    private static void EncodeMatrix3(BinaryWriter writer, float3x3 value)
    {
        WriteFloat3(writer, value.c0);
        WriteFloat3(writer, value.c1);
        WriteFloat3(writer, value.c2);
    }

    private static float3x3 DecodeMatrix3(BinaryReader reader)
    {
        var c0 = new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var c1 = new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var c2 = new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return new float3x3(c0, c1, c2);
    }

    private static void WriteFloat3(BinaryWriter writer, in float3 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
        writer.Write(value.z);
    }

    private static void EncodeMatrix(BinaryWriter writer, float4x4 value)
    {
        void Column(in float4 c)
        {
            writer.Write(c.x);
            writer.Write(c.y);
            writer.Write(c.z);
            writer.Write(c.w);
        }
        Column(value.c0);
        Column(value.c1);
        Column(value.c2);
        Column(value.c3);
    }

    private static float4x4 DecodeMatrix(BinaryReader reader)
    {
        float4 Column() => new float4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var c0 = Column();
        var c1 = Column();
        var c2 = Column();
        var c3 = Column();
        return new float4x4(c0, c1, c2, c3);
    }

    private static void EncodeNullableFloat3(BinaryWriter writer, float3? value)
    {
        writer.Write(value.HasValue);
        if (value is { } v)
        {
            writer.Write(v.x);
            writer.Write(v.y);
            writer.Write(v.z);
        }
    }

    // the post effect colours, a filter or lift left unset carries no colour at all
    private static void EncodeNullableColorHDR(BinaryWriter writer, colorHDR? value)
    {
        writer.Write(value.HasValue);
        if (value is { } c)
        {
            writer.Write(c.r);
            writer.Write(c.g);
            writer.Write(c.b);
            writer.Write(c.a);
        }
    }

    private static colorHDR? DecodeNullableColorHDR(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
            return null;
        return new colorHDR(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static float3? DecodeNullableFloat3(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
            return null;
        return new float3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static void EncodeNullableBodyNode(BinaryWriter writer, BodyNode? value)
    {
        bool hasValue = value.HasValue;
        writer.Write(hasValue);
        if (hasValue)
        {
            writer.Write((int)value.GetValueOrDefault());
        }
    }

    // a BloomEffect's Blend, a nullable enum with no coder would go out as an empty marker
    private static void EncodeNullableBloomBlend(BinaryWriter writer, Components.BloomBlend? value)
    {
        writer.Write(value.HasValue);
        if (value.HasValue)
            writer.Write((int)value.GetValueOrDefault());
    }

    private static Components.BloomBlend? DecodeNullableBloomBlend(BinaryReader reader)
        => reader.ReadBoolean() ? (Components.BloomBlend)reader.ReadInt32() : null;

    // post effect switches and a vignette's centre, unset is a real value for them
    private static void EncodeNullableBool(BinaryWriter writer, bool? value)
    {
        writer.Write(value.HasValue);
        if (value.HasValue)
            writer.Write(value.GetValueOrDefault());
    }

    private static bool? DecodeNullableBool(BinaryReader reader)
        => reader.ReadBoolean() ? reader.ReadBoolean() : null;

    private static void EncodeNullableFloat2(BinaryWriter writer, float2? value)
    {
        writer.Write(value.HasValue);
        if (value.HasValue)
        {
            var v = value.GetValueOrDefault();
            writer.Write(v.x);
            writer.Write(v.y);
        }
    }

    private static float2? DecodeNullableFloat2(BinaryReader reader)
        => reader.ReadBoolean() ? new float2(reader.ReadSingle(), reader.ReadSingle()) : null;

    private static BodyNode? DecodeNullableBodyNode(BinaryReader reader)
    {
        bool hasValue = reader.ReadBoolean();
        if (hasValue)
        {
            return (BodyNode)reader.ReadInt32();
        }
        return null;
    }

    // marker then payload like the nullable body node. avatar clip planes are a float? each and a nullable with no
    // coder silently falls through to the fucking object encoder
    private static void EncodeNullableFloat(BinaryWriter writer, float? value)
    {
        bool hasValue = value.HasValue;
        writer.Write(hasValue);
        if (hasValue)
        {
            writer.Write(value.GetValueOrDefault());
        }
    }

    private static float? DecodeNullableFloat(BinaryReader reader)
    {
        bool hasValue = reader.ReadBoolean();
        if (hasValue)
        {
            return reader.ReadSingle();
        }
        return null;
    }

    // a grabbables held priority is an int? and with no coder it goes as an empty marker, every other machine reads
    // null and every encode logs a line
    private static void EncodeNullableInt(BinaryWriter writer, int? value)
    {
        bool hasValue = value.HasValue;
        writer.Write(hasValue);
        if (hasValue)
        {
            writer.Write(value.GetValueOrDefault());
        }
    }

    private static int? DecodeNullableInt(BinaryReader reader)
    {
        bool hasValue = reader.ReadBoolean();
        if (hasValue)
        {
            return reader.ReadInt32();
        }
        return null;
    }

    private static void EncodeObject(BinaryWriter writer, object value)
    {
        // System.Object members get a null marker so the stream stays aligned
        writer.Write(false); // false = no data
    }

    private static object DecodeObject(BinaryReader reader)
    {
        // consume the null marker so the stream stays aligned
        reader.ReadBoolean();
        return null!;
    }
}
