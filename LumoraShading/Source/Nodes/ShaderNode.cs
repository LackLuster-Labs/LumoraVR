// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Shading;

// Run bodies never execute, only declare ports. behaviour lives on [Glsl] or an Emit override -xlinka
public abstract class ShaderNode : ValueNode
{
    // emitted last, once per stage, only for its inputs of that stage
    public virtual bool IsOutput => false;

    public virtual void Emit(ShaderNodeContext context) => context.EmitGlsl();

    protected static NotSupportedException GpuOnly => new("a shader node runs on the GPU, never here");
}
