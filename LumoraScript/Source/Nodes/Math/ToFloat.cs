// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Wasm;

namespace Lumora.Script;

// a double too big for float is infinity. narrow ints arrive already widened, so one signed conversion covers sbyte through ushort
[FormerName("ToFloatVector", Signature = "int2")]
[Node("Math/Conversion/To Float", Description = "Converts a number to a float, rounding to the nearest float, ties to even. An int vector converts lane by lane.",
    Keywords = "cast, convert, number type")]
public sealed class ToFloat : ValueNode
{
    [Wasm(WasmOp.F32ConvertI32S)] public static float Run(int value) => value;
    [Wasm(WasmOp.F32ConvertI64S)] public static float Run(long value) => value;
    [Wasm(WasmOp.F32DemoteF64)] public static float Run(double value) => (float)value;
    public static float Run(Half value) => (float)value;
    [Wasm(WasmOp.F32ConvertI32S)] public static float Run(sbyte value) => value;
    [Wasm(WasmOp.F32ConvertI32S)] public static float Run(byte value) => value;
    [Wasm(WasmOp.F32ConvertI32S)] public static float Run(short value) => value;
    [Wasm(WasmOp.F32ConvertI32S)] public static float Run(ushort value) => value;
    [Wasm(WasmOp.F32ConvertI32U)] public static float Run(uint value) => value;

    // past long.MaxValue its halved with the lost bit kept then goes through the signed conversion
    // that rounds once and the same everywhere, the direct unsigned cast double-rounds on some machines ffs
    [Wasm(WasmOp.F32ConvertI64U)]
    public static float Run(ulong value) => value <= long.MaxValue ? (long)value : 2f * (long)((value >> 1) | (value & 1));

    public static float Run(ScriptBigInt? value) => (float)ScriptBigInt.ToDouble(value);

    // past 16777216 a float can't hold every int, a lane lands on the nearest one it can
    public static float2 Run(int2 value) => new(value.x, value.y);
    public static float3 Run(int3 value) => new(value.x, value.y, value.z);
    public static float4 Run(int4 value) => new(value.x, value.y, value.z, value.w);

    // a bool is 1 for true and 0 for false, same for every number conversion -xlinka
    [Wasm(WasmOp.F32ConvertI32U)] public static float Run(bool value) => value ? 1f : 0f;
}
