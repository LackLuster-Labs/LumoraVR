// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// field releases the keys on submit, so On Edit Ended fires just before -xlinka
[Node("UI/Text Input/On Text Submitted", Description = "Someone pressed enter in the single line text field bound as its source, else the one on the object the nodes stand on.")]
[SourcedEvent]
[ActedEvent]
public sealed class OnTextSubmitted : EventNode<TextSubmitted>
{
}
