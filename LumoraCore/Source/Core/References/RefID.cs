// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Core;

// low 8 bits: user byte (0 authority, 1-253 per user, 254 local only, 255 reserved). high 56 bits: position counter in that domain
[StructLayout(LayoutKind.Sequential)]
public readonly struct RefID : IEquatable<RefID>, IComparable<RefID>
{
    public static readonly RefID Null = default;

    public const int USER_BITS = 8;

    public const ulong USER_MASK = 0xFFUL;

    public const ulong ID_MASK = ~USER_MASK;

    public const ulong MaxPosition = 0x00FFFFFFFFFFFFFFUL;

    private readonly ulong _value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RefID(ulong value) => _value = value;

    public ulong RawValue
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _value;
    }

    public bool IsNull
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _value == 0;
    }

    public bool IsValid
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _value != 0;
    }

    public bool IsLocalID
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GetUserByte() == RefIDConstants.LOCAL_BYTE;
    }

    public bool IsAuthorityID
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GetUserByte() == RefIDConstants.AUTHORITY_BYTE;
    }

    public bool IsUserID
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            byte userByte = GetUserByte();
            return userByte >= RefIDConstants.FIRST_USER_BYTE && userByte <= RefIDConstants.MAX_USER_BYTE;
        }
    }

    public bool IsReserved
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GetUserByte() == RefIDConstants.RESERVED_BYTE;
    }

    public bool IsNetworked
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => !IsLocalID && !IsNull;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte GetUserByte() => (byte)(_value & USER_MASK);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong GetPosition() => _value >> USER_BITS;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool BelongsToUser(byte userByte) => GetUserByte() == userByte;

    // [start, end)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsInRange(RefID start, RefID end) => _value >= start._value && _value < end._value;

    // [start, end]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsInRangeInclusive(RefID start, RefID end) => _value >= start._value && _value <= end._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long DistanceTo(RefID other) => (long)((other._value - _value) >> USER_BITS);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RefID Offset(long amount) => new RefID((ulong)((long)_value + (amount << USER_BITS)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RefID Next() => new RefID(_value + (1UL << USER_BITS));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RefID Previous() => new RefID(_value - (1UL << USER_BITS));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RefID WithPosition(ulong position) => Construct(GetUserByte(), position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RefID WithUserByte(byte userByte) => Construct(userByte, GetPosition());

    #region Static Construction

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID Construct(byte userByte, ulong position)
    {
        return new RefID((position << USER_BITS) | (userByte & USER_MASK));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ExtractID(RefID id, out ulong position, out byte user)
    {
        position = (ulong)id >> USER_BITS;
        user = (byte)((ulong)id & USER_MASK);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID GetRangeStart(byte userByte) => Construct(userByte, 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID GetRangeEnd(byte userByte) => Construct(userByte, MaxPosition);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID GetRangeEndExclusive(byte userByte)
    {
        if (userByte == 255) return new RefID(ulong.MaxValue);
        return Construct((byte)(userByte + 1), 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID CreateAuthority(ulong position) => Construct(RefIDConstants.AUTHORITY_BYTE, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID CreateLocal(ulong position) => Construct(RefIDConstants.LOCAL_BYTE, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID CreateUser(byte userByte, ulong position)
    {
        if (userByte < RefIDConstants.FIRST_USER_BYTE || userByte > RefIDConstants.MAX_USER_BYTE)
            throw new ArgumentOutOfRangeException(nameof(userByte),
                $"User byte must be between {RefIDConstants.FIRST_USER_BYTE} and {RefIDConstants.MAX_USER_BYTE}");
        return Construct(userByte, position);
    }

    public static bool TryParse(string str, out RefID refId)
    {
        refId = Null;
        if (string.IsNullOrEmpty(str)) return false;

        if (str == "RefID.Null" || str == "Null" || str == "0")
        {
            refId = Null;
            return true;
        }

        if (str.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (ulong.TryParse(str.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out ulong val))
            {
                refId = new RefID(val);
                return true;
            }
        }

        if (ulong.TryParse(str, out ulong rawValue))
        {
            refId = new RefID(rawValue);
            return true;
        }

        // structured "Domain:Position"
        int colonIndex = str.IndexOf(':');
        if (colonIndex > 0)
        {
            string domainPart = str.Substring(0, colonIndex);
            string positionPart = str.Substring(colonIndex + 1);

            byte userByte;
            if (domainPart.Equals("Auth", StringComparison.OrdinalIgnoreCase))
                userByte = RefIDConstants.AUTHORITY_BYTE;
            else if (domainPart.Equals("Local", StringComparison.OrdinalIgnoreCase))
                userByte = RefIDConstants.LOCAL_BYTE;
            else if (domainPart.Equals("Reserved", StringComparison.OrdinalIgnoreCase))
                userByte = RefIDConstants.RESERVED_BYTE;
            else if (domainPart.StartsWith("User[") && domainPart.EndsWith("]"))
            {
                if (!byte.TryParse(domainPart.AsSpan(5, domainPart.Length - 6), out userByte))
                    return false;
            }
            else
                return false;

            if (ulong.TryParse(positionPart, System.Globalization.NumberStyles.HexNumber, null, out ulong position))
            {
                refId = Construct(userByte, position);
                return true;
            }
        }

        return false;
    }

    public static RefID Parse(string str)
    {
        if (!TryParse(str, out RefID refId))
            throw new FormatException($"Cannot parse '{str}' as RefID");
        return refId;
    }

    #endregion

    #region Operators

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator ulong(RefID id) => id._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator RefID(ulong value) => new RefID(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator ==(RefID left, RefID right) => left._value == right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator !=(RefID left, RefID right) => left._value != right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator <(RefID left, RefID right) => left._value < right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator >(RefID left, RefID right) => left._value > right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator <=(RefID left, RefID right) => left._value <= right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator >=(RefID left, RefID right) => left._value >= right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID operator +(RefID id, ulong offset) => new RefID(id._value + offset);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID operator +(RefID id, int offset) => new RefID((ulong)((long)id._value + offset));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID operator -(RefID id, ulong offset) => new RefID(id._value - offset);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID operator -(RefID id, int offset) => new RefID((ulong)((long)id._value - offset));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong operator -(RefID left, RefID right) => left._value - right._value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID operator ++(RefID id) => new RefID(id._value + (1UL << USER_BITS));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefID operator --(RefID id) => new RefID(id._value - (1UL << USER_BITS));

    #endregion

    #region Equality & Comparison

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Equals(RefID other) => _value == other._value;

    public override bool Equals(object? obj) => obj is RefID other && Equals(other);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override int GetHashCode() => _value.GetHashCode();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int CompareTo(RefID other) => _value.CompareTo(other._value);

    #endregion

    #region String Formatting

    public override string ToString()
    {
        if (IsNull) return "RefID.Null";

        byte userByte = GetUserByte();
        ulong position = GetPosition();

        string userLabel = userByte switch
        {
            RefIDConstants.AUTHORITY_BYTE => "Auth",
            RefIDConstants.LOCAL_BYTE => "Local",
            RefIDConstants.RESERVED_BYTE => "Reserved",
            _ => $"User[{userByte:D3}]"
        };

        return $"{userLabel}:{position:X14}";
    }

    public string ToHexString() => $"0x{_value:X16}";

    public string ToDecimalString() => _value.ToString();

    #endregion
}

public static class RefIDConstants
{
    public const byte AUTHORITY_BYTE = 0;

    // not networked
    public const byte LOCAL_BYTE = 254;

    public const byte RESERVED_BYTE = 255;

    public const byte MAX_USER_BYTE = 253;

    public const byte FIRST_USER_BYTE = 1;

    public const int MAX_USERS = MAX_USER_BYTE;

    public const ulong IDS_PER_DOMAIN = RefID.MaxPosition;

    // host reserves these for the User object and its members, joiner allocates above
    // both ends have to read this constant or a joiners own number collides once the User grows a member -xlinka
    public const ulong USER_JOIN_HEADROOM = 4096;

    // host mints a users script ids this far above the range start, the users machine counts up from the start
    // a byte handed on starts its next user past the last id registered so the ranges only climb
    public const ulong SCRIPT_RANGE_OFFSET = 1UL << 36;

    public static ulong ScriptRangeStart(ulong grantPosition)
        => grantPosition < RefID.MaxPosition - 2 * SCRIPT_RANGE_OFFSET ? System.Math.Max(grantPosition, 1UL) + SCRIPT_RANGE_OFFSET : 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsValidUserByte(byte userByte) =>
        userByte >= FIRST_USER_BYTE && userByte <= MAX_USER_BYTE;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsValidAllocationByte(byte userByte) =>
        userByte != RESERVED_BYTE;
}

public readonly struct RefIDRange
{
    // inclusive
    public readonly RefID Start;

    // exclusive
    public readonly RefID End;

    public byte UserByte => Start.GetUserByte();

    public ulong Count => End - Start;

    public bool IsEmpty => Start >= End;

    public bool IsValid => Start.IsValid && End.IsValid && Start < End;

    public RefIDRange(RefID start, RefID end)
    {
        Start = start;
        End = end;
    }

    public static RefIDRange ForUserByte(byte userByte)
    {
        return new RefIDRange(
            RefID.GetRangeStart(userByte),
            RefID.GetRangeEndExclusive(userByte)
        );
    }

    public static RefIDRange Authority => ForUserByte(RefIDConstants.AUTHORITY_BYTE);

    public static RefIDRange Local => ForUserByte(RefIDConstants.LOCAL_BYTE);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(RefID id) => id.IsInRange(Start, End);

    public void Deconstruct(out RefID start, out RefID end)
    {
        start = Start;
        end = End;
    }

    public bool Overlaps(RefIDRange other) => Start < other.End && End > other.Start;

    public RefIDRange Intersect(RefIDRange other)
    {
        RefID newStart = Start > other.Start ? Start : other.Start;
        RefID newEnd = End < other.End ? End : other.End;
        return new RefIDRange(newStart, newEnd);
    }

    public override string ToString() => $"[{Start} - {End}) ({Count} IDs)";
}
