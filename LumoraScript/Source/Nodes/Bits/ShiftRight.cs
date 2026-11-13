// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// not inlined, the shift op and C# both wrap the count around the width, daft, so 8 >> 32 would stay 8
// a count of the width or more, or below 0, shifts every bit out and leaves only the sign of a signed number
[Node("Math/Bits/Shift Right", Description = "Moves every bit down count places.",
    Keywords = "shr, sar, bit shift, divide by power of two")]
public sealed class ShiftRight : ValueNode
{
    public static int Run(int value, int count) => value >> ((uint)count >= 32u ? 31 : count);
    public static long Run(long value, long count) => value >> ((ulong)count >= 64ul ? 63 : (int)count);
    public static uint Run(uint value, uint count) => count >= 32u ? 0u : value >> (int)count;
    public static ulong Run(ulong value, ulong count) => count >= 64ul ? 0ul : value >> (int)count;
    public static long Run(long value, int count) => value >> ((uint)count >= 64u ? 63 : count);
    public static uint Run(uint value, int count) => (uint)count >= 32u ? 0u : value >> count;
    public static ulong Run(ulong value, int count) => (uint)count >= 64u ? 0ul : value >> count;
}
