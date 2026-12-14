// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Tools/On Tool Unequipped", Description = "Whoever had the tool bound as its source, else the one the nodes stand on, put it away or swapped it for another.")]
[FormerName("OnToolDequipped")]
[SourcedEvent]
[ActedEvent]
public sealed class OnToolUnequipped : EventNode<ToolUnequipped>
{
}
