// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Shading;

// Code always sits next to any operator as is, a name, call, constructor, swizzle of one of those, or a literal with
// negative ones bracketed
public readonly record struct GlslValue(string Code, ShaderType Type)
{
    public override string ToString() => $"{Code} : {Type}";
}
