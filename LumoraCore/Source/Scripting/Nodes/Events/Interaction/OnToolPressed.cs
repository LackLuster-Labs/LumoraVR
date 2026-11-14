// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Tools/On Tool Pressed", Description = "Whoever has the scripted tool bound as its source, else the one on the object the nodes stand on, equipped pressed its primary or secondary button.")]
[SourcedEvent]
[ActedEvent]
public sealed class OnToolPressed : EventNode<ToolPressed>
{
}
