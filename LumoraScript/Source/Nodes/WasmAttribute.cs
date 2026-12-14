// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// the C# body stays as the reference the instruction has to match
// Lanes has to match the overloads lane count, its a check not a setting
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class WasmAttribute : Attribute
{
    public byte Opcode { get; }
    public int Lanes { get; init; }

    public WasmAttribute(byte opcode)
    {
        Opcode = opcode;
    }
}
