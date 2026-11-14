// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("UI/Drag and Drop/On Drop Received", Description = "The drop surface bound as its source, else the one on the object the nodes stand on, took something someone let go of above it and set it down.")]
[SourcedEvent]
[ActedEvent]
public sealed class OnDropReceived : EventNode<DropReceived>
{
}
