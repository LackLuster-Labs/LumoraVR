// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Functions/Function", Description = "Defines a reusable function in this graph, with its own inputs and outputs of any types, read off this card in its body. Type them in Ports under the card's options, like a:float,b:string|sum:float, or drop a wire on the title of this card, its Return or a call to add one of that wire's type. End its body with Return.",
    Keywords = "parameters, arguments, inputs, outputs, return values, subroutine, procedure, define function")]
public sealed class Function : ScriptNode
{
}
