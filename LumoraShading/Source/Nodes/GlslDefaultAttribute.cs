// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Shading;

// unwired unset input value when it isnt a constant, like mesh UV, surface normal, or a default C# cant spell like white
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class GlslDefaultAttribute : Attribute
{
    public string Code { get; }

    public GlslDefaultAttribute(string code)
    {
        Code = code;
    }
}
