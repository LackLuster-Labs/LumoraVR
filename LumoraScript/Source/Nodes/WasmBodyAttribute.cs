// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// named method takes a WasmBodyWriter. the run has to match the C# body bit for bit, same sums same order
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class WasmBodyAttribute : Attribute
{
    public string Writer { get; }

    public WasmBodyAttribute(string writer)
    {
        Writer = writer;
    }
}
