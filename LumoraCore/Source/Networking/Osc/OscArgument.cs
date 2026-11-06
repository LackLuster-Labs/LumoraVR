// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Math;

namespace Lumora.Core.Networking.Osc;

// Tag is the type tag letter. c holds a byte, r is R, G, B, A high byte first
public readonly struct OscArgument : IEquatable<OscArgument>
{
    private readonly long _bits;
    private readonly object? _object;

    public char Tag { get; }

    private OscArgument(char tag, long bits, object? value = null)
    {
        Tag = tag;
        _bits = bits;
        _object = value;
    }

    public static OscArgument Int(int value) => new('i', value);
    public static OscArgument Long(long value) => new('h', value);
    public static OscArgument Float(float value) => new('f', BitConverter.SingleToInt32Bits(value));
    public static OscArgument Double(double value) => new('d', BitConverter.DoubleToInt64Bits(value));
    public static OscArgument String(string? value) => value == null ? Null : new('s', 0, value);
    public static OscArgument Symbol(string? value) => value == null ? Null : new('S', 0, value);
    public static OscArgument Blob(byte[]? value) => value == null ? Null : new('b', 0, value);
    public static OscArgument Time(ulong ntp) => new('t', unchecked((long)ntp));
    public static OscArgument Byte(byte value) => new('c', value);
    public static OscArgument Rgba(uint value) => new('r', value);
    public static OscArgument Bool(bool value) => new(value ? 'T' : 'F', 0);
    public static OscArgument Null => new('N', 0);
    public static OscArgument Impulse => new('I', 0);

    public int AsInt => (int)_bits;
    public long AsLong => _bits;
    public float AsFloat => BitConverter.Int32BitsToSingle((int)_bits);
    public double AsDouble => BitConverter.Int64BitsToDouble(_bits);
    public ulong AsTime => unchecked((ulong)_bits);
    public byte AsByte => (byte)_bits;
    public uint AsRgba => (uint)_bits;
    public string? AsString => _object as string;
    public byte[]? AsBlob => _object as byte[];

    // exact type only, i doesn't read as float. a mismatch is a setup mistake, don't guess
    // N reads as the type's default
    public bool TryGet<T>(out T value)
    {
        value = default!;
        if (Tag == 'N')
            return true;
        object? boxed = default(T) switch
        {
            int => Tag == 'i' ? AsInt : null,
            long => Tag == 'h' ? AsLong : null,
            float => Tag == 'f' ? AsFloat : null,
            double => Tag == 'd' ? AsDouble : null,
            bool => Tag == 'T' ? true : Tag == 'F' ? false : null,
            byte => Tag == 'c' ? AsByte : null,
            color => Tag == 'r' ? ToColor(AsRgba) : null,
            colorHDR => Tag == 'r' ? (colorHDR)ToColor(AsRgba) : null,
            DateTime => Tag == 't' ? OscTime.ToDateTime(AsTime) : null,
            _ => typeof(T) == typeof(string) && Tag is 's' or 'S' ? AsString : null,
        };
        if (boxed == null)
            return false;
        value = (T)boxed;
        return true;
    }

    // sync field value to OSC, types with no OSC letter send as N
    public static OscArgument From<T>(T value) => value switch
    {
        int v => Int(v),
        long v => Long(v),
        float v => Float(v),
        double v => Double(v),
        string v => String(v),
        bool v => Bool(v),
        byte v => Byte(v),
        color v => Rgba(ToRgba(v)),
        colorHDR v => Rgba(ToRgba(v.ToLDR())),
        DateTime v => Time(OscTime.FromDateTime(v)),
        _ => Null,
    };

    internal static color ToColor(uint rgba)
        => new((rgba >> 24) / 255f, ((rgba >> 16) & 0xFF) / 255f, ((rgba >> 8) & 0xFF) / 255f, (rgba & 0xFF) / 255f);

    internal static uint ToRgba(color c)
        => (uint)(ToByte(c.r) << 24) | (uint)(ToByte(c.g) << 16) | (uint)(ToByte(c.b) << 8) | ToByte(c.a);

    private static byte ToByte(float channel)
    {
        if (!(channel > 0f))
            return 0;
        return channel >= 1f ? (byte)255 : (byte)(channel * 255f + 0.5f);
    }

    public bool Equals(OscArgument other)
    {
        if (Tag != other.Tag || _bits != other._bits)
            return false;
        if (_object is byte[] blob)
            return other._object is byte[] theirs && blob.AsSpan().SequenceEqual(theirs);
        return Equals(_object, other._object);
    }

    public override bool Equals(object? obj) => obj is OscArgument other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Tag, _bits, _object is string text ? text.GetHashCode() : 0);

    public static bool operator ==(OscArgument a, OscArgument b) => a.Equals(b);

    public static bool operator !=(OscArgument a, OscArgument b) => !a.Equals(b);

    // human readable value
    public override string ToString() => Tag switch
    {
        'i' or 'h' or 'c' => _bits.ToString(CultureInfo.InvariantCulture),
        'f' => AsFloat.ToString("0.###", CultureInfo.InvariantCulture),
        'd' => AsDouble.ToString("0.#####", CultureInfo.InvariantCulture),
        's' or 'S' => $"\"{AsString}\"",
        'b' => $"{AsBlob?.Length ?? 0} bytes",
        't' => OscTime.ToDateTime(AsTime).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        'r' => "#" + AsRgba.ToString("X8", CultureInfo.InvariantCulture),
        'T' => "true",
        'F' => "false",
        'N' => "null",
        'I' => "impulse",
        _ => Tag.ToString(),
    };
}
