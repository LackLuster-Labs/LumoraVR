// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Shading;

// runs a Loom value node's [Gpu] code in a shader graph. not a node itself so it never shows in a browser -xlinka
internal sealed class SharedShaderNode : ShaderNode
{
    public static readonly SharedShaderNode Instance = new();
}
