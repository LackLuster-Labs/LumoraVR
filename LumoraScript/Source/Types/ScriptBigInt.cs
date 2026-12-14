// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Numerics;

namespace Lumora.Script;

// Cap integer size because host calls cannot be interrupted by the script budget; large multiplication, powers and formatting can stall or exhaust memory. - xlinka
public sealed class ScriptBigInt : IEquatable<ScriptBigInt>, IComparable<ScriptBigInt>
{
    public const int MaxBits = 1 << 18;

    public static readonly ScriptBigInt Zero = new(BigInteger.Zero);
    public static readonly ScriptBigInt One = new(BigInteger.One);

    public BigInteger Value { get; }

    private ScriptBigInt(BigInteger value) => Value = value;

    public static ScriptBigInt Of(BigInteger value)
    {
        if (value.IsZero)
            return Zero;
        if (value.IsOne)
            return One;
        Fits(value.GetBitLength());
        return new ScriptBigInt(value);
    }

    // an unset handle is 0
    public static BigInteger ValueOf(ScriptBigInt? number) => number?.Value ?? BigInteger.Zero;

    public static long Bits(ScriptBigInt? number) => number == null ? 0 : (long)number.Value.GetBitLength();

    public static void Fits(long bits)
    {
        if (bits > MaxBits)
            throw new OverflowException($"the answer would be a big integer of more than {MaxBits:N0} bits");
    }

    // decimal with optional sign, or hex after 0x. surrounding spaces and _ between digits allowed
    // invalid or too long text is rejected
    public static bool TryParse(string? text, out ScriptBigInt number)
    {
        number = Zero;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var trimmed = text.Trim().Replace("_", string.Empty, StringComparison.Ordinal);
        bool negative = false;
        if (trimmed.Length > 0 && (trimmed[0] == '-' || trimmed[0] == '+'))
        {
            negative = trimmed[0] == '-';
            trimmed = trimmed[1..];
        }
        if (trimmed.Length == 0)
            return false;
        BigInteger value;
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            var digits = trimmed[2..];
            if (digits.Length == 0 || (long)digits.Length * 4 > MaxBits + 4)
                return false;
            // leading 0 stops the top hex digit reading as a sign
            if (!BigInteger.TryParse("0" + digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
                return false;
        }
        else
        {
            foreach (char c in trimmed)
            {
                if (c is < '0' or > '9')
                    return false;
            }
            if ((long)trimmed.Length * 3322 / 1000 > MaxBits + 4)
                return false;
            if (!BigInteger.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out value))
                return false;
        }
        if (value.GetBitLength() > MaxBits)
            return false;
        number = Of(negative ? -value : value);
        return true;
    }

    public static ScriptBigInt Add(ScriptBigInt? a, ScriptBigInt? b) => Of(ValueOf(a) + ValueOf(b));

    public static ScriptBigInt Subtract(ScriptBigInt? a, ScriptBigInt? b) => Of(ValueOf(a) - ValueOf(b));

    public static ScriptBigInt Multiply(ScriptBigInt? a, ScriptBigInt? b)
    {
        Fits(Bits(a) + Bits(b) - 1);
        return Of(ValueOf(a) * ValueOf(b));
    }

    // x / 0 is zero, same as the other integer divisions
    public static ScriptBigInt Divide(ScriptBigInt? a, ScriptBigInt? b) => ValueOf(b).IsZero ? Zero : Of(BigInteger.Divide(ValueOf(a), ValueOf(b)));

    public static ScriptBigInt Remainder(ScriptBigInt? a, ScriptBigInt? b) => ValueOf(b).IsZero ? Zero : Of(BigInteger.Remainder(ValueOf(a), ValueOf(b)));

    public static ScriptBigInt Negate(ScriptBigInt? value) => Of(-ValueOf(value));

    public static ScriptBigInt Abs(ScriptBigInt? value) => Of(BigInteger.Abs(ValueOf(value)));

    public static ScriptBigInt Min(ScriptBigInt? a, ScriptBigInt? b) => Compare(a, b) <= 0 ? a ?? Zero : b ?? Zero;

    public static ScriptBigInt Max(ScriptBigInt? a, ScriptBigInt? b) => Compare(a, b) >= 0 ? a ?? Zero : b ?? Zero;

    public static int Compare(ScriptBigInt? a, ScriptBigInt? b) => ValueOf(a).CompareTo(ValueOf(b));

    public static int Sign(ScriptBigInt? value) => ValueOf(value).Sign;

    public static ScriptBigInt GreatestCommonDivisor(ScriptBigInt? a, ScriptBigInt? b)
        => Of(BigInteger.GreatestCommonDivisor(ValueOf(a), ValueOf(b)));

    // negative power gives the whole part of 1 over it, 0 for anything bigger than 1 in size, 1 over 0 stops the call
    public static ScriptBigInt Pow(ScriptBigInt? value, int power)
    {
        var x = ValueOf(value);
        if (power < 0)
        {
            if (x.IsZero)
                throw new DivideByZeroException("0 to a power below zero");
            return BigInteger.Abs(x).IsOne ? Of(x.Sign < 0 && (power & 1) != 0 ? BigInteger.MinusOne : BigInteger.One) : Zero;
        }
        long bits = (long)BigInteger.Abs(x).GetBitLength();
        if (bits > 1)
            Fits((bits - 1) * power + 1);
        return Of(BigInteger.Pow(x, power));
    }

    // modular power without building the full power, for keys and checksums. modulus 0 or a negative power stops the
    // call
    // each power bit squares a modulus-sized number so both are capped at PowModBits, the largest keys in use
    public const int PowModBits = 4096;

    public static ScriptBigInt PowMod(ScriptBigInt? value, ScriptBigInt? power, ScriptBigInt? modulus)
    {
        if (ValueOf(power).Sign < 0)
            throw new ArgumentOutOfRangeException(nameof(power), "Power Mod takes a power of 0 or more");
        if (Bits(power) > PowModBits || Bits(modulus) > PowModBits)
            throw new OverflowException($"Power Mod takes a power and a modulus of up to {PowModBits:N0} bits");
        return Of(BigInteger.ModPow(ValueOf(value), ValueOf(power), ValueOf(modulus)));
    }

    // clamps to the long range when too big
    public static long ToLong(ScriptBigInt? value)
    {
        var x = ValueOf(value);
        return x > long.MaxValue ? long.MaxValue : x < long.MinValue ? long.MinValue : (long)x;
    }

    public static int ToInt(ScriptBigInt? value)
    {
        var x = ValueOf(value);
        return x > int.MaxValue ? int.MaxValue : x < int.MinValue ? int.MinValue : (int)x;
    }

    // nearest double, infinite past its range
    public static double ToDouble(ScriptBigInt? value) => (double)ValueOf(value);

    // whole part of a double, non-finite gives 0
    public static ScriptBigInt FromDouble(double value) => double.IsFinite(value) ? Of(new BigInteger(Math.Truncate(value))) : Zero;

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public string ToHex()
    {
        var magnitude = BigInteger.Abs(Value).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        return (Value.Sign < 0 ? "-0x" : "0x") + (magnitude.Length == 0 ? "0" : magnitude);
    }

    public bool Equals(ScriptBigInt? other) => other is not null && Value.Equals(other.Value);

    public override bool Equals(object? obj) => obj is ScriptBigInt other && Value.Equals(other.Value);

    public override int GetHashCode() => Value.GetHashCode();

    public int CompareTo(ScriptBigInt? other) => Value.CompareTo(ValueOf(other));
}
