// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Shading;

// ports written {name}. no semicolon = expression, the one output. semicolons = statements setting every output
// Needs = GlslLibrary functions called. Stages = where its allowed to run
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class GlslAttribute : Attribute
{
    public string Code { get; }
    public string[] Needs { get; init; } = Array.Empty<string>();
    public ShaderStage Stages { get; init; } = ShaderStage.Any;

    public GlslAttribute(string code)
    {
        Code = code;
    }
}
