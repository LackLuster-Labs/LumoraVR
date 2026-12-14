// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// State belongs to each script instance and is local to its machine; values can be read anywhere a ValueNode can. - xlinka
public abstract class MemoryNode : ScriptNode
{
    public abstract void Build(FlowBuilder f);
}
