// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Script;

namespace Lumora.Core;

// the definition type controls accepted storage; the requested type controls reads
// ScriptTextForm supplies the shared text format; reads allow matching types, numeric conversions or text - xlinka
public static class CloudVariableValues
{
    public const string Text = "string";
    public const string Address = "uri";
    public const int TextMax = 256;
    public const int SizedTextMax = 8192;
    public const int AddressMax = 512;
    public const int ValueMax = 1024;

    private const string SizedPrefix = "string:";

    private enum Lane { Bool, Int, Long, Byte, SByte, Short, UShort, UInt, ULong, Float, Double, Date, Span, Guid }

    private static readonly Dictionary<string, (Lane Lane, int Count)> Shapes = new(StringComparer.Ordinal)
    {
        ["bool"] = (Lane.Bool, 1),
        ["int"] = (Lane.Int, 1),
        ["long"] = (Lane.Long, 1),
        ["byte"] = (Lane.Byte, 1),
        ["sbyte"] = (Lane.SByte, 1),
        ["short"] = (Lane.Short, 1),
        ["ushort"] = (Lane.UShort, 1),
        ["uint"] = (Lane.UInt, 1),
        ["ulong"] = (Lane.ULong, 1),
        ["float"] = (Lane.Float, 1),
        ["double"] = (Lane.Double, 1),
        ["float2"] = (Lane.Float, 2),
        ["float3"] = (Lane.Float, 3),
        ["float4"] = (Lane.Float, 4),
        ["floatQ"] = (Lane.Float, 4),
        ["color"] = (Lane.Float, 4),
        ["colorHDR"] = (Lane.Float, 4),
        ["float2x2"] = (Lane.Float, 4),
        ["float3x3"] = (Lane.Float, 9),
        ["float4x4"] = (Lane.Float, 16),
        ["rect"] = (Lane.Float, 4),
        ["bounds"] = (Lane.Float, 6),
        ["int2"] = (Lane.Int, 2),
        ["int3"] = (Lane.Int, 3),
        ["int4"] = (Lane.Int, 4),
        ["bool2"] = (Lane.Bool, 2),
        ["bool3"] = (Lane.Bool, 3),
        ["bool4"] = (Lane.Bool, 4),
        ["datetime"] = (Lane.Date, 1),
        ["timespan"] = (Lane.Span, 1),
        ["guid"] = (Lane.Guid, 1),
    };

    private static readonly HashSet<string> BoolWords = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "1", "0", "yes", "no", "on", "off" };

    private static readonly char[] LaneSeparators = { ',', ';', ' ' };

    public static bool IsType(string? type)
        => type != null && (type == Text || type == Address || Shapes.ContainsKey(type) || SizedLimit(type) > 0);

    public static bool Supports(Type type)
        => ScriptTypes.TryGet(type, out var script) && (script == ScriptTypes.String || script.ClrType == typeof(Uri) || Shapes.ContainsKey(script.Name));

    public static string TypeOf(Type type)
    {
        var script = ScriptTypes.Get(type);
        return script == ScriptTypes.String ? Text : script.ClrType == typeof(Uri) ? Address : script.Name;
    }

    public static string? Format<T>(T value)
    {
        var type = ScriptTypes.Get(typeof(T));
        if (type == ScriptTypes.String)
            return value as string;
        if (value is Uri address)
            return address.OriginalString;
        if (typeof(T) == typeof(Uri))
            return null;
        return ScriptTextForm.Format(type, value);
    }

    // same accept rules as the service
    public static bool Accepts(string type, string? text)
    {
        if (type == Text)
            return text == null || text.Length <= TextMax;
        if (type == Address)
            return IsAddress(text);
        int sized = SizedLimit(type);
        if (sized > 0)
            return text == null || text.Length <= sized;
        if (text == null || text.Length > ValueMax || !Shapes.TryGetValue(type, out var shape))
            return false;
        if (shape.Count == 1)
            return Parses(shape.Lane, text);
        var lanes = Lanes(text);
        if (lanes.Length != shape.Count)
            return false;
        foreach (var lane in lanes)
        {
            if (!Parses(shape.Lane, lane))
                return false;
        }
        return true;
    }

    // nothing stored, no default, or text that isn't a T all read as default(T)
    public static T Read<T>(string type, string? text)
    {
        var wanted = ScriptTypes.Get(typeof(T));
        if (wanted == ScriptTypes.String)
            return (T)(object)(text ?? string.Empty);
        if (text == null)
            return default!;
        if (typeof(T) == typeof(Uri))
        {
            string bare = text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
            return Uri.TryCreate(bare, UriKind.Absolute, out var address) ? (T)(object)address : default!;
        }
        bool same = type == wanted.Name;
        if (!same && !(IsNumber(type) && IsNumber(wanted.Name)))
            return default!;
        if (same && ScriptTextForm.TryParse(wanted, text, out var parsed) && parsed is T exact)
            return exact;
        return Number<T>(text);
    }

    private static T Number<T>(string text)
    {
        var invariant = CultureInfo.InvariantCulture;
        var trimmed = text.Trim();
        object? value = null;
        if (typeof(T) == typeof(float) && float.TryParse(trimmed, NumberStyles.Float, invariant, out float single))
            value = single;
        else if (typeof(T) == typeof(double) && double.TryParse(trimmed, NumberStyles.Float, invariant, out double precise))
            value = precise;
        else if (long.TryParse(trimmed, NumberStyles.Integer, invariant, out long whole))
            value = Whole(typeof(T), whole);
        else if (ulong.TryParse(trimmed, NumberStyles.Integer, invariant, out ulong big) && typeof(T) == typeof(ulong))
            value = big;
        else if (double.TryParse(trimmed, NumberStyles.Float, invariant, out double real) && System.Math.Floor(real) == real
                 && real is > long.MinValue and < long.MaxValue)
            value = Whole(typeof(T), (long)real);
        return value is T number ? number : default!;
    }

    private static object? Whole(Type type, long value)
    {
        if (type == typeof(int)) return value is >= int.MinValue and <= int.MaxValue ? (int)value : null;
        if (type == typeof(long)) return value;
        if (type == typeof(float)) return (float)value;
        if (type == typeof(double)) return (double)value;
        if (type == typeof(byte)) return value is >= byte.MinValue and <= byte.MaxValue ? (byte)value : null;
        if (type == typeof(sbyte)) return value is >= sbyte.MinValue and <= sbyte.MaxValue ? (sbyte)value : null;
        if (type == typeof(short)) return value is >= short.MinValue and <= short.MaxValue ? (short)value : null;
        if (type == typeof(ushort)) return value is >= ushort.MinValue and <= ushort.MaxValue ? (ushort)value : null;
        if (type == typeof(uint)) return value is >= uint.MinValue and <= uint.MaxValue ? (uint)value : null;
        if (type == typeof(ulong)) return value >= 0 ? (ulong)value : null;
        return null;
    }

    private static bool IsNumber(string type)
        => type is "int" or "long" or "float" or "double" or "byte" or "sbyte" or "short" or "ushort" or "uint" or "ulong";

    // string:N, N plain digits from 1 to 8192, else 0
    private static int SizedLimit(string type)
    {
        if (!type.StartsWith(SizedPrefix, StringComparison.Ordinal))
            return 0;
        var digits = type.AsSpan(SizedPrefix.Length);
        if (digits.Length is 0 or > 4 || digits[0] == '0')
            return 0;
        foreach (char digit in digits)
        {
            if (digit is < '0' or > '9')
                return 0;
        }
        int limit = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        return limit <= SizedTextMax ? limit : 0;
    }

    // absolute with its own scheme, one pair of wrapping double quotes is stripped first
    private static bool IsAddress(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return true;
        if (text.Length > AddressMax)
            return false;
        string bare = text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
        if (bare.Length == 0)
            return true;
        return Uri.TryCreate(bare, UriKind.Absolute, out var address) && address.Scheme.Length > 1
            && bare.StartsWith(address.Scheme + ":", StringComparison.OrdinalIgnoreCase);
    }

    private static string[] Lanes(string text)
    {
        string inner = text.Trim();
        if (inner.Length >= 2 && ((inner[0] == '[' && inner[^1] == ']') || (inner[0] == '(' && inner[^1] == ')')))
            inner = inner[1..^1];
        return inner.Split(LaneSeparators, StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool Parses(Lane lane, string text)
    {
        var invariant = CultureInfo.InvariantCulture;
        return lane switch
        {
            Lane.Bool => BoolWords.Contains(text),
            Lane.Int => int.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.Long => long.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.Byte => byte.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.SByte => sbyte.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.Short => short.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.UShort => ushort.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.UInt => uint.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.ULong => ulong.TryParse(text.Trim(), NumberStyles.Integer, invariant, out _),
            Lane.Float => float.TryParse(text.Trim(), NumberStyles.Float, invariant, out _),
            Lane.Double => double.TryParse(text.Trim(), NumberStyles.Float, invariant, out _),
            Lane.Date => DateTime.TryParse(text, invariant, DateTimeStyles.RoundtripKind, out _),
            Lane.Span => TimeSpan.TryParse(text, invariant, out _),
            Lane.Guid => Guid.TryParse(text, out _),
            _ => false,
        };
    }
}
