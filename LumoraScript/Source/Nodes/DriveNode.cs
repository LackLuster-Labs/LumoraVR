// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Compute drives every frame on every peer, with no event inputs; writes remain local. - xlinka
public abstract class DriveNode : ScriptNode
{
    public abstract void Build(FlowBuilder f);
}
