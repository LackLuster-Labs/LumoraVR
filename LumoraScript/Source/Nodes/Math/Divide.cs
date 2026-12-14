// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Wasm;

namespace Lumora.Script;

// no integer form is inlined, x / 0 is 0 where C# and div throw and int.MinValue / -1 wraps back to itself like
// Negate where C# and div_s both bloody trap
[Variadic]
[Node("Math/Divide", Description = "Divides the first value by the second, then by each further input in turn. A whole number divided by zero gives 0.",
    Keywords = "quotient, over, ratio")]
public sealed class Divide : ValueNode
{
    public static int Run(int a = 1, int b = 1) => b == 0 ? 0 : b == -1 ? unchecked(-a) : a / b;
    public static long Run(long a = 1L, long b = 1L) => b == 0L ? 0L : b == -1L ? unchecked(-a) : a / b;
    [Wasm(WasmOp.F32Div)] public static float Run(float a = 1f, float b = 1f) => a / b;
    [Wasm(WasmOp.F64Div)] public static double Run(double a = 1d, double b = 1d) => a / b;
    [Wasm(WasmOp.F32Div, Lanes = 3)] public static float3 Run([Default(1)] float3 a, [Default(1)] float3 b) => a / b;
    public static float3 Run([Default(1)] float3 a, float b = 1f) => a / b;
    [Wasm(WasmOp.F32Div, Lanes = 2)] public static float2 Run([Default(1)] float2 a, [Default(1)] float2 b) => a / b;
    [Wasm(WasmOp.F32Div, Lanes = 4)] public static float4 Run([Default(1)] float4 a, [Default(1)] float4 b) => a / b;
    public static float2 Run([Default(1)] float2 a, float b = 1f) => a / b;
    public static float4 Run([Default(1)] float4 a, float b = 1f) => a / b;
    public static float2 Run(float a = 1f, [Default(1)] float2 b = default) => new(a / b.x, a / b.y);
    public static float3 Run(float a = 1f, [Default(1)] float3 b = default) => new(a / b.x, a / b.y, a / b.z);
    public static float4 Run(float a = 1f, [Default(1)] float4 b = default) => new(a / b.x, a / b.y, a / b.z, a / b.w);
    public static int2 Run([Default(1)] int2 a, [Default(1)] int2 b) => new(Run(a.x, b.x), Run(a.y, b.y));
    public static int3 Run([Default(1)] int3 a, [Default(1)] int3 b) => new(Run(a.x, b.x), Run(a.y, b.y), Run(a.z, b.z));
    public static int4 Run([Default(1)] int4 a, [Default(1)] int4 b) => new(Run(a.x, b.x), Run(a.y, b.y), Run(a.z, b.z), Run(a.w, b.w));
    public static int2 Run([Default(1)] int2 a, int b = 1) => new(Run(a.x, b), Run(a.y, b));
    public static int3 Run([Default(1)] int3 a, int b = 1) => new(Run(a.x, b), Run(a.y, b), Run(a.z, b));
    public static int4 Run([Default(1)] int4 a, int b = 1) => new(Run(a.x, b), Run(a.y, b), Run(a.z, b), Run(a.w, b));
    public static int2 Run(int a = 1, [Default(1)] int2 b = default) => new(Run(a, b.x), Run(a, b.y));
    public static int3 Run(int a = 1, [Default(1)] int3 b = default) => new(Run(a, b.x), Run(a, b.y), Run(a, b.z));
    public static int4 Run(int a = 1, [Default(1)] int4 b = default) => new(Run(a, b.x), Run(a, b.y), Run(a, b.z), Run(a, b.w));
    public static color Run([Default(1)] color a, float b = 1f) => a / b;
    public static colorHDR Run([Default(1)] colorHDR a, float b = 1f) => a / b;
    public static uint Run(uint a = 1u, uint b = 1u) => b == 0u ? 0u : a / b;
    public static ulong Run(ulong a = 1ul, ulong b = 1ul) => b == 0ul ? 0ul : a / b;
    public static TimeSpan Run(TimeSpan a, double b = 1d) => ClampedTime.Span(a.Ticks / b);

    [Wasm(WasmOp.F32Div, Lanes = 4)]
    public static color Run([Default(1)] color a, [Default(1)] color b) => new(a.r / b.r, a.g / b.g, a.b / b.b, a.a / b.a);

    [Wasm(WasmOp.F32Div, Lanes = 4)]
    public static colorHDR Run([Default(1)] colorHDR a, [Default(1)] colorHDR b) => new(a.r / b.r, a.g / b.g, a.b / b.b, a.a / b.a);

    public static ScriptBigInt Run(ScriptBigInt? a, ScriptBigInt? b) => ScriptBigInt.Divide(a, b);
}
