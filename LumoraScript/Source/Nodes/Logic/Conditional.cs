// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// only the picked value is worked out so a Conditional can guard an input that would go wrong
[Picks]
[Node("Logic/Conditional", Description = "Chooses between two values according to a boolean condition. Only the chosen value is worked out.",
    Keywords = "ternary, if else, choose, pick, switch, either")]
public sealed class Conditional<T> : ValueNode
{
    public static T Run(bool condition, T whenTrue, T whenFalse) => condition ? whenTrue : whenFalse;
}
