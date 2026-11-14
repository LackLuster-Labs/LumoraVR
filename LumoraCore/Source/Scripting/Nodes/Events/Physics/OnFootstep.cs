// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/On Footstep", Description = "Anyone's foot came down in this world, a step or both feet on landing.",
    Keywords = "footstep, step, walk, foot, land, landing")]
public sealed class OnFootstep : EventNode<Footstep>
{
}
