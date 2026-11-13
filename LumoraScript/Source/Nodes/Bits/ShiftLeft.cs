// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// not inlined, the shift op and C# both stupidly wrap the count around the width so 1 << 32 would stay 1
// a count of the width or more, or below 0, shifts every bit out
[Node("Math/Bits/Shift Left", Description = "Moves every bit up count places, zeros coming in at the bottom.",
    Keywords = "shl, bit shift, multiply by power of two")]
public sealed class ShiftLeft : ValueNode
{
    public static int Run(int value, int count) => (uint)count >= 32u ? 0 : value << count;
    public static long Run(long value, long count) => (ulong)count >= 64ul ? 0L : value << (int)count;
    public static uint Run(uint value, uint count) => count >= 32u ? 0u : value << (int)count;
    public static ulong Run(ulong value, ulong count) => count >= 64ul ? 0ul : value << (int)count;
    public static long Run(long value, int count) => (uint)count >= 64u ? 0L : value << count;
    public static uint Run(uint value, int count) => (uint)count >= 32u ? 0u : value << count;
    public static ulong Run(ulong value, int count) => (uint)count >= 64u ? 0ul : value << count;
}
