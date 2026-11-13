// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Script;

// enum values sorted by number, aliases collapsed into one step. cached once per enum for the enum nodes
// flags enums accept any mix of their flags, not only the named mixes -xlinka
internal static class EnumSteps<T> where T : struct, Enum
{
    public static readonly T[] Values = Order();

    private static readonly TypeCode Underlying = Type.GetTypeCode(typeof(T));
    private static readonly bool IsFlags = typeof(T).IsDefined(typeof(FlagsAttribute), false);
    private static readonly ulong AllFlags = Flags();

    // uint enums pass their bits through, wider ones give the low 32
    public static int ToInt(T value) => unchecked((int)Bits(value));

    // false if the number names no value, for flags a bit no flag has, or doesnt fit the underlying type
    public static bool TryFromInt(int number, out T value)
    {
        value = default;
        bool fits = Underlying switch
        {
            TypeCode.SByte => number is >= sbyte.MinValue and <= sbyte.MaxValue,
            TypeCode.Byte => number is >= byte.MinValue and <= byte.MaxValue,
            TypeCode.Int16 => number is >= short.MinValue and <= short.MaxValue,
            TypeCode.UInt16 => number is >= ushort.MinValue and <= ushort.MaxValue,
            TypeCode.UInt64 => number >= 0,
            _ => true,
        };
        if (!fits)
            return false;
        var candidate = Underlying == TypeCode.UInt32
            ? (T)Enum.ToObject(typeof(T), unchecked((uint)number))
            : (T)Enum.ToObject(typeof(T), number);
        if (!IsValid(candidate))
            return false;
        value = candidate;
        return true;
    }

    public static bool IsValid(T value)
        => IsFlags ? (Bits(value) & ~AllFlags) == 0 : Array.BinarySearch(Values, value) >= 0;

    public static T Shift(T value, int steps)
    {
        var values = Values;
        int count = values.Length;
        if (count == 0 || steps == 0)
            return value;
        int index = Array.BinarySearch(values, value);
        long target;
        if (index >= 0)
            target = (long)index + steps;
        else
            target = steps > 0 ? (long)~index + steps - 1 : (long)~index + steps;
        return values[(int)(((target % count) + count) % count)];
    }

    // sign-extended for signed underlying types
    private static ulong Bits(T value) => Underlying switch
    {
        TypeCode.Byte or TypeCode.UInt16 or TypeCode.UInt32 or TypeCode.UInt64 => Convert.ToUInt64(value, CultureInfo.InvariantCulture),
        _ => unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture)),
    };

    private static T[] Order()
    {
        var all = Enum.GetValues<T>();
        Array.Sort(all, Comparer<T>.Default);
        var distinct = new List<T>(all.Length);
        foreach (var value in all)
        {
            if (distinct.Count == 0 || !EqualityComparer<T>.Default.Equals(distinct[^1], value))
                distinct.Add(value);
        }
        return distinct.ToArray();
    }

    private static ulong Flags()
    {
        ulong all = 0;
        foreach (var value in Values)
            all |= Bits(value);
        return all;
    }
}
