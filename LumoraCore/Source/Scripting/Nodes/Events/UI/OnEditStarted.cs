// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("UI/Text Input/On Edit Started", Description = "Someone started typing into the text field bound as its source, else the one on the object the nodes stand on: they clicked it, or something gave it to them.")]
[SourcedEvent]
[ActedEvent]
public sealed class OnEditStarted : EventNode<EditStarted>
{
}
