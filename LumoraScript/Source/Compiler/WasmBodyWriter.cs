// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Wasm;

namespace Lumora.Script;

// WasmBody emitters allow numeric instructions, lanes, constants and scratch locals. No memory, calls or control-flow instructions; select can choose between values. - xlinka
public sealed class WasmBodyWriter
{
    private readonly WasmFunctionBuilder _f;
    private readonly Action<int, int> _load;
    private readonly int[][] _outputs;

    internal WasmBodyWriter(WasmFunctionBuilder f, Action<int, int> load, int[][] outputs)
    {
        _f = f;
        _load = load;
        _outputs = outputs;
    }

    public WasmBodyWriter In(int input, int lane)
    {
        _load(input, lane);
        return this;
    }

    public WasmBodyWriter Out(int output, int lane)
    {
        _f.LocalSet(_outputs[output][lane]);
        return this;
    }

    public WasmBodyWriter Op(byte opcode)
    {
        if (opcode != WasmOp.Select && !InlineOps.TryGet(opcode, out _))
            throw new InvalidOperationException($"opcode 0x{opcode:X2} cannot go in an inlined body");
        _f.Op(opcode);
        return this;
    }

    public WasmBodyWriter F32(float value)
    {
        _f.F32Const(value);
        return this;
    }

    public WasmBodyWriter I32(int value)
    {
        _f.I32Const(value);
        return this;
    }

    public int Temp(WasmValueType type) => _f.AddLocal(type);

    public WasmBodyWriter Get(int temp)
    {
        _f.LocalGet(temp);
        return this;
    }

    public WasmBodyWriter Set(int temp)
    {
        _f.LocalSet(temp);
        return this;
    }

    public WasmBodyWriter Tee(int temp)
    {
        _f.LocalTee(temp);
        return this;
    }
}
