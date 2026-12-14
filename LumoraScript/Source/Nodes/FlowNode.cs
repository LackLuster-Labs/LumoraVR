// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Build declares ports and picks one FlowBuilder shape. the registry runs it once at startup, the compiler lowers the shape
public abstract class FlowNode : ScriptNode
{
    public abstract void Build(FlowBuilder f);
}
