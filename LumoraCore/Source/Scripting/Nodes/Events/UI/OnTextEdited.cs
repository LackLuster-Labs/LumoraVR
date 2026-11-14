// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("UI/Text Input/On Text Edited", Description = "Starts flow when someone changes the source text field by typing, returning its current text.")]
[SourcedEvent]
[ActedEvent]
public sealed class OnTextEdited : EventNode<TextEdited>
{
}
