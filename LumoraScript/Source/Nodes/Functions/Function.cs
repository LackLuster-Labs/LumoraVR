// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Functions/Function", Description = "Defines a reusable function in this graph, with its own inputs and outputs of any types. + Input and + Output on the card add them, the rows under its dots name them, set their types and put them in order. Its body starts at next, reads the inputs off this card and ends at the Return that comes with it. A wire dropped on the title of this card, its Return or a call adds one of that wire's type.",
    Keywords = "parameters, arguments, inputs, outputs, return values, subroutine, procedure, define function")]
public sealed class Function : ScriptNode
{
}
