// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// ports as {name}, no semicolon means an expression that becomes the one output. floats, vectors, colours only
// a node a shader graph already has under the same name keeps the shader one -xlinka
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class GpuAttribute : Attribute
{
    public string Code { get; }

    // shader library functions the code calls
    public string[] Needs { get; init; } = Array.Empty<string>();

    public GpuAttribute(string code)
    {
        Code = code;
    }
}
