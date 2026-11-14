// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Grabbing/On Let Go", Description = "Whoever held the object bound as its source, else the one the nodes stand on, let go of it.",
    Keywords = "let go, drop, release, throw")]
[SourcedEvent]
[ActedEvent]
public sealed class OnLetGo : EventNode<GrabEnded>
{
}
